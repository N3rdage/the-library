# Run the BookTracker.Tools.SetImport console tool against the staging or
# production Azure SQL database: validate a set file and print the plan
# (dry run, the default), or write it with -Apply.
#
# Connects via AAD (Drew is SQL AAD admin on the server per deploy.ps1's
# `sqlAadAdminObjectId = $me.Id` wiring) — there are no SQL-auth credentials
# to handle.
#
# Prereqs:
#   - .NET SDK on PATH (the script invokes `dotnet run` against the
#     BookTracker.Tools.SetImport project).
#   - Az PowerShell modules (auto-installed if missing).
#   - Signed-in Az account with permission to (a) read the SQL server
#     resource, (b) temporarily add a firewall rule and flip public network
#     access. Same temp-firewall pattern as dump-prod-to-json.ps1.
#   - Caller is the SQL server's AAD admin, or has a database user with
#     read (and, for -Apply, write) rights on the chosen database.
#
# Typical run (staging first, dry run by default):
#   ./infra/import-set.ps1 -File .\my-set.json
#   ./infra/import-set.ps1 -File .\my-set.json -Apply
#   ./infra/import-set.ps1 -File .\my-set.json -Slot production -Apply
# It uses the signed-in Azure account's subscription and prints its name first;
# -TenantId / -SubscriptionId pick a different one.
#
# Databases (same SQL server): staging = booktracker-staging,
# production = booktracker.
#
# Confirmation: -Slot production together with -Apply is the only run that
# changes production data, so once signed in, and before the firewall or public
# access changes, the script asks you to type the database name (the prompt names
# the subscription when it was not given). Anything else aborts with exit code 2. (Read-Host
# was chosen over SupportsShouldProcess because -Confirm:$false or a stray
# $ConfirmPreference can silently skip that prompt.)
#
# Exit code: the tool's own, after cleanup.
#   0  the plan has no conflict (and, with -Apply, it was written)
#   1  the file has a problem or the plan has a conflict; nothing was written
#   2  bad arguments, no connection, or the database could not be read/written
#   Every failure before the tool runs (missing file, the tool does not
#   build, declined confirmation, Azure sign-in, server lookup or firewall
#   change) also exits 2, so 1 always means the tool read the file and wrote
#   nothing.
#
# Cost / impact:
#   - Without -Apply: read-only.
#   - With -Apply: the tool writes the whole plan in one transaction.
#   - Firewall rule is opened for the caller's public IP and removed in the
#     `finally` block, even if the dotnet step fails.

[CmdletBinding()]
param(
    # Optional: when omitted, the signed-in Azure account's tenant and subscription are used.
    [string] $TenantId,
    [string] $SubscriptionId,
    [Parameter(Mandatory)] [string] $File,

    [ValidateSet('staging','production')]
    [string] $Slot                = 'staging',
    [switch] $Apply,

    [string] $AppName             = 'booktracker',
    [string] $ResourceGroupName   = 'rg-booktracker-prod'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# ---- Resolve inputs and confirm (before touching Azure) ----------------------
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
$databaseName = if ($Slot -eq 'production') { $AppName } else { "$AppName-staging" }

if (-not (Test-Path -LiteralPath $File -PathType Leaf)) {
    Write-Error "Set file not found: $File" -ErrorAction Continue
    exit 2
}
$filePath = (Resolve-Path -LiteralPath $File).ProviderPath

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Write-Error "dotnet is not on PATH. Install the .NET SDK from https://dotnet.microsoft.com/." -ErrorAction Continue
    exit 2
}

# Built before anything in Azure changes, so a compile error is not mistaken
# for the tool's own exit code 1.
$cliProject = Join-Path $repoRoot 'BookTracker.Tools.SetImport' 'BookTracker.Tools.SetImport.csproj'
Write-Host "Building the set import tool..."
& dotnet build $cliProject --configuration Release --nologo --verbosity quiet
if ($LASTEXITCODE -ne 0) {
    Write-Error "The set import tool did not build (exit $LASTEXITCODE); nothing was done." -ErrorAction Continue
    exit 2
}

$mode = if ($Apply) { 'APPLY (writes)' } else { 'dry run (read-only)' }
Write-Host "Set file: $filePath"
Write-Host "Target:   $Slot ($databaseName), $mode"

# ---- Modules, sign-in and the SQL server ------------------------------------
try {
    $required = @('Az.Accounts','Az.Resources','Az.Sql')
    foreach ($m in $required) {
        if (-not (Get-Module -ListAvailable -Name $m)) {
            Write-Host "Installing $m..."
            Install-Module $m -Scope CurrentUser -Force -AllowClobber -Repository PSGallery
        }
        Import-Module $m -ErrorAction Stop | Out-Null
    }
    Import-Module (Join-Path $PSScriptRoot 'PublicIpv4.psm1') -Force
    Import-Module (Join-Path $PSScriptRoot 'SqlFirewallCleanup.psm1') -Force

    Import-Module (Join-Path $PSScriptRoot 'AzureTarget.psm1') -Force

    Write-Host "Connecting to Azure..."
    $target = Resolve-AzureTarget -TenantId $TenantId -SubscriptionId $SubscriptionId
    Write-AzureTarget $target
    Assert-ResourceGroupInTarget -Target $target -ResourceGroupName $ResourceGroupName

    # Naming convention from resources.bicep: "<AppName>-sql-<uniqueSuffix>".
    # Same lookup as dump-prod-to-json.ps1 / refresh-local-db.ps1.
    $sqlServers = Get-AzSqlServer -ResourceGroupName $ResourceGroupName
    $sqlServer = $sqlServers | Where-Object { $_.ServerName -like "$AppName-sql-*" } | Select-Object -First 1
    if (-not $sqlServer) {
        throw "No SQL server matching '$AppName-sql-*' found in resource group '$ResourceGroupName'."
    }
}
catch {
    Write-Error "Azure sign-in or the SQL server lookup failed; nothing was changed: $_" -ErrorAction Continue
    exit 2
}
$sqlServerName = $sqlServer.ServerName
$sqlServerFqdn = "$sqlServerName.database.windows.net"
Write-Host "SQL: $sqlServerFqdn / $databaseName"

# After sign-in, so the prompt can name the subscription; before the firewall or public
# access change, so declining leaves Azure as it was.
if ($Slot -eq 'production' -and $Apply) {
    $where = if ($target.Resolved) { " in subscription '$($target.SubscriptionName)'" } else { '' }
    $answer = Read-Host "This will WRITE to the production database$where. Type '$databaseName' to continue"
    if ($answer -ne $databaseName) {
        Write-Error "Confirmation did not match '$databaseName'; nothing was done." -ErrorAction Continue
        exit 2
    }
}

# ---- Open temp firewall, run the tool, clean up ------------------------------
# Public access and the firewall rule change inside the try, so the finally
# undoes whatever part of them happened, even when a step fails.
$publicAccessWas = $sqlServer.PublicNetworkAccess
$tempRuleName = "import-$([guid]::NewGuid().ToString('N').Substring(0,8))"
$exitCode = 2
try {
    # Checked before the server's public access or firewall changes.
    $myIp = Get-PublicIpv4Address
    if ($publicAccessWas -ne 'Enabled') {
        Write-Host "Temporarily enabling SQL public network access..."
        Set-AzSqlServer -ResourceGroupName $ResourceGroupName -ServerName $sqlServerName -PublicNetworkAccess 'Enabled' | Out-Null
    }

    Write-Host "Adding temp firewall rule for $myIp ($tempRuleName)..."
    New-AzSqlServerFirewallRule `
        -ResourceGroupName $ResourceGroupName `
        -ServerName $sqlServerName `
        -FirewallRuleName $tempRuleName `
        -StartIpAddress $myIp `
        -EndIpAddress $myIp | Out-Null
    # Server-side propagation can lag the API response (~5-10s).
    Start-Sleep -Seconds 10

    # AAD-auth connection string. `Active Directory Default` picks up
    # the Az PowerShell session via Azure.Identity's DefaultAzureCredential
    # chain. Same auth mode the App Service uses (app-config.bicep).
    $connStr = "Server=tcp:$sqlServerFqdn,1433;Database=$databaseName;Authentication=Active Directory Default;Encrypt=True;TrustServerCertificate=False;"
    $env:ConnectionStrings__DefaultConnection = $connStr

    $toolArgs = @('--file', $filePath)
    if ($Apply) { $toolArgs += '--apply' }

    Write-Host "Running set import..."
    Write-Host ""
    & dotnet run --project $cliProject --configuration Release --no-build -- @toolArgs
    $exitCode = $LASTEXITCODE
}
catch {
    Write-Error "Opening the firewall for this run failed; the tool did not run: $_" -ErrorAction Continue
    $exitCode = 2
}
finally {
    # Always clean up — don't leave a stale firewall rule pointing at
    # the caller's IP, and don't leave the SQL server publicly reachable
    # if it wasn't before.
    Write-Host ""
    Write-Host "Removing temp firewall rule..."
    Remove-AzSqlServerFirewallRule `
        -ResourceGroupName $ResourceGroupName `
        -ServerName $sqlServerName `
        -FirewallRuleName $tempRuleName `
        -Force -ErrorAction SilentlyContinue | Out-Null

    if ($publicAccessWas -ne 'Enabled') {
        Write-Host "Restoring SQL public network access to '$publicAccessWas'..."
        Set-AzSqlServer -ResourceGroupName $ResourceGroupName -ServerName $sqlServerName -PublicNetworkAccess $publicAccessWas -ErrorAction SilentlyContinue | Out-Null
    }

    Remove-Item Env:\ConnectionStrings__DefaultConnection -ErrorAction SilentlyContinue

    # Read the state back; the clean-up above ran with errors silenced.
    $cleanupOk = Confirm-SqlFirewallCleanup -ResourceGroupName $ResourceGroupName -ServerName $sqlServerName -RuleName $tempRuleName -ExpectedPublicAccess $publicAccessWas
}

if (-not $cleanupOk -and $exitCode -eq 0) { $exitCode = 3 }

Write-Host ""
switch ($exitCode) {
    0 {
        if ($Apply) { Write-Host "Done. The plan was written to '$databaseName'." }
        else        { Write-Host "Done. The plan has no conflict; nothing was written (dry run). Re-run with -Apply to write it." }
    }
    1 { Write-Host "The set file has a problem or the plan has a conflict. Nothing was written." }
    2 { Write-Host "The tool could not run: bad arguments, no connection, or the database could not be read or written." }
    3 { Write-Host "The tool finished, but the SQL firewall clean-up could not be confirmed. Run the commands printed above by hand." }
    default { Write-Host "The tool exited with unexpected code $exitCode." }
}
exit $exitCode
