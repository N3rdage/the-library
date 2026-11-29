# Checks or sets one API key in the app's Key Vault: the Anthropic key
# (secret AIAnthropicApiKey) or the Trove key (secret TroveApiKey), and nothing else.
# Run it on your own machine, signed in as yourself.
#
# Typical runs:
#   ./infra/set-api-key.ps1 -Key Anthropic -Action Check
#   ./infra/set-api-key.ps1 -Key Trove -Action Set
#
# Without -Key or -Action the script asks. The value is never a parameter: -Action Set
# asks for it at a hidden prompt, so it stays out of shell history and process listings.
#
# Check says whether the secret exists, when it was last set (UTC), and for production
# and each slot whether the app is on the secret's current version. It shows no part of a
# value. Set stores a new version of the secret, then asks production and each slot to
# refresh its Key Vault references at once; it does not wait for them. Run Check
# afterwards to see each slot on the new version.
#
# A stored value cannot be read back from a laptop: the vault denies public network
# access, and Azure Resource Manager, the only route in, never returns a secret's value.
# A key that is lost is replaced at the provider and set again here.
#
# Every call goes through Azure Resource Manager, never the vault's own endpoint, the same
# route the Bicep deployment and infra/rotate-easy-auth-secret.ps1 use. The signed-in
# account needs Contributor or Owner on the resource group, which covers
# Microsoft.KeyVault/vaults/secrets/read and write and the web app's configuration reads
# and refresh. No Key Vault data-plane role is needed.
#
# Nothing identifying is printed: no vault name, site name, id, subscription, tenant,
# resource path or secret version. A failure prints an HTTP status and an error code.

[CmdletBinding()]
param(
    [ValidateSet('Anthropic', 'Trove')] [string] $Key,
    [ValidateSet('Check', 'Set')] [string] $Action,
    # Only needed if your default sign-in lands in a different tenant from the app's.
    [string] $TenantId = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

Import-Module (Join-Path $PSScriptRoot 'EasyAuthRotation.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'AzureArm.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'ApiKeySecret.psm1') -Force

$ResourceGroupName = 'rg-booktracker-prod'
$WebApiVersion = '2022-03-01'
$VaultApiVersion = '2023-07-01'

try {
    # ---- Which key, which action ---------------------------------------------
    # Prompted answers go into fresh variables: assigning an off-list answer to the
    # ValidateSet parameters would fail with PowerShell's error instead of the one below.
    $keyAnswer = if ($Key) { $Key } else { Read-Host 'Which key (Anthropic or Trove)' }
    $secret = Resolve-ApiKeySecret -Name $keyAnswer
    $actionAnswer = if ($Action) { $Action } else { Read-Host 'Which action (Check or Set)' }
    if ($actionAnswer -ine 'Check' -and $actionAnswer -ine 'Set') { throw 'The action must be Check or Set.' }
    $chosenAction = if ($actionAnswer -ieq 'Set') { 'Set' } else { 'Check' }

    foreach ($m in @('Az.Accounts', 'Az.Resources', 'Az.KeyVault')) {
        if (-not (Get-Module -ListAvailable -Name $m)) {
            Write-Host "Installing $m..."
            Install-Module $m -Scope CurrentUser -Force -AllowClobber -Repository PSGallery
        }
        Import-Module $m -ErrorAction Stop
    }

    Write-Host 'Signing in to Azure...'
    if ($TenantId) { Connect-AzAccount -Tenant $TenantId | Out-Null } else { Connect-AzAccount | Out-Null }

    # ---- Find the resource group, the vault, the web app and its slots --------
    $found = @()
    foreach ($sub in (Get-AzSubscription -WarningAction SilentlyContinue)) {
        try { Set-AzContext -Subscription $sub.Id -Tenant $sub.TenantId -WarningAction SilentlyContinue | Out-Null }
        catch { continue }
        $rg = Get-AzResourceGroup -Name $ResourceGroupName -ErrorAction SilentlyContinue
        if ($rg) { $found += [pscustomobject]@{ Subscription = $sub.Id; Tenant = $sub.TenantId } }
    }
    if ($found.Count -ne 1) {
        throw "Expected exactly one resource group named $ResourceGroupName, found $($found.Count). If it is in another tenant, run again with -TenantId."
    }
    Set-AzContext -Subscription $found[0].Subscription -Tenant $found[0].Tenant | Out-Null
    $subscriptionId = $found[0].Subscription

    $vaults = @(Get-AzKeyVault -ResourceGroupName $ResourceGroupName)
    if ($vaults.Count -ne 1) { throw "Expected exactly one Key Vault in the resource group, found $($vaults.Count)." }
    $vaultName = $vaults[0].VaultName

    $sitesResponse = Invoke-Arm -Method GET -Path "/subscriptions/$subscriptionId/resourceGroups/$ResourceGroupName/providers/Microsoft.Web/sites?api-version=$WebApiVersion"
    if ($sitesResponse.StatusCode -ne 200) {
        throw "Listing the web apps returned HTTP $($sitesResponse.StatusCode) ($(Get-ArmErrorCode $sitesResponse))."
    }
    $sites = @(($sitesResponse.Content | ConvertFrom-Json).value | Where-Object { $_ })
    if ($sites.Count -ne 1) { throw "Expected exactly one web app in the resource group, found $($sites.Count)." }
    $site = $sites[0]

    $targets = [System.Collections.Generic.List[object]]::new()
    $targets.Add([pscustomobject]@{ Label = 'production'; Id = $site.id })
    $slotsResponse = Invoke-Arm -Method GET -Path "$($site.id)/slots?api-version=$WebApiVersion"
    if ($slotsResponse.StatusCode -ne 200) {
        throw "Listing the web app's slots returned HTTP $($slotsResponse.StatusCode) ($(Get-ArmErrorCode $slotsResponse))."
    }
    foreach ($slot in @(($slotsResponse.Content | ConvertFrom-Json).value | Where-Object { $_ })) {
        # A slot's name comes back as <site>/<slot>; only the slot part is printed.
        $slotName = ("$($slot.name)" -split '/')[-1]
        $targets.Add([pscustomobject]@{ Label = "slot $slotName"; Id = $slot.id })
    }

    $secretPath = "/subscriptions/$subscriptionId/resourceGroups/$ResourceGroupName/providers/Microsoft.KeyVault/vaults/$vaultName/secrets/$($secret.SecretName)?api-version=$VaultApiVersion"

    if ($chosenAction -eq 'Check') {
        # ---- Check -------------------------------------------------------------
        $r = Invoke-Arm -Method GET -Path $secretPath
        if ($r.StatusCode -eq 404) {
            Write-Host "$($secret.Selector) key: no secret is stored yet. Run with -Action Set."
            return
        }
        if ($r.StatusCode -ne 200) { throw "Reading the secret returned HTTP $($r.StatusCode) ($(Get-ArmErrorCode $r))." }
        $props = ($r.Content | ConvertFrom-Json).properties
        $currentVersion = Get-SecretVersionFromUri -SecretUriWithVersion $props.secretUriWithVersion
        Write-Host "$($secret.Selector) key: stored."
        if ($props.attributes.updated) {
            $when = [DateTimeOffset]::FromUnixTimeSeconds([int64]$props.attributes.updated).UtcDateTime
            Write-Host "  Last set: $($when.ToString('yyyy-MM-dd HH:mm')) UTC"
        }
        foreach ($t in $targets) {
            $ref = Invoke-Arm -Method GET -Path "$($t.Id)/config/configreferences/appsettings/$($secret.SettingName)?api-version=$WebApiVersion"
            $body = $null
            if ($ref.StatusCode -eq 200) { $body = $ref.Content | ConvertFrom-Json }
            Write-Host "  $($t.Label): $(Get-SlotKeyStatus -StatusCode $ref.StatusCode -Reference $body -CurrentVersion $currentVersion)"
        }
        return
    }

    # ---- Set -----------------------------------------------------------------
    $secure = Read-Host "Paste the $($secret.Selector) key (hidden)" -AsSecureString
    $bstr = [IntPtr]::Zero
    $plain = $null
    $payload = $null
    try {
        if ($null -eq $secure -or $secure.Length -eq 0) { throw 'The value is empty; nothing was changed.' }
        $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
        $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
        $payload = Get-SecretPayload -Value $plain
        $put = Invoke-Arm -Method PUT -Path $secretPath -Payload $payload
    }
    finally {
        if ($bstr -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
        $plain = $null
        $payload = $null
        if ($secure) { $secure.Dispose() }
    }
    if ($put.StatusCode -notin 200, 201) {
        throw "Storing the key returned HTTP $($put.StatusCode) ($(Get-ArmErrorCode $put)). Nothing was changed."
    }
    Write-Host "$($secret.Selector) key: stored as a new version."

    Write-Host 'Asking App Service to refresh its Key Vault references...'
    foreach ($t in $targets) {
        $err = Request-ReferenceRefresh -Target $t
        if ($err) { Write-Host "  $($t.Label): refresh failed ($err)." }
        else { Write-Host "  $($t.Label): refresh requested." }
    }
    Write-Host ''
    Write-Host "Done. Run again with -Key $($secret.Selector) -Action Check to see each slot on the new version."
}
catch {
    # Messages thrown above are safe to show; an error from any other source is reported
    # by type only, as its text can carry a path, a name or a body.
    $safe = $_.Exception -is [System.Management.Automation.RuntimeException] -and $_.Exception.GetType().Name -eq 'RuntimeException'
    if ($safe) { Write-Host "Failed: $($_.Exception.Message)" }
    else { Write-Host "Failed: an unexpected error ($($_.Exception.GetType().Name))." }
    exit 1
}
