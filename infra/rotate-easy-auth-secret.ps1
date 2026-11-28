# Rotates the Easy Auth client secret on the Library-Patrons app registration:
# adds a new password, writes its value to Key Vault, makes App Service take it,
# and only then removes the older passwords.
#
# Called from .github/workflows/rotate-easy-auth-secret.yml on a twice-yearly
# schedule (and for manual workflow_dispatch). Also runnable locally for one-off
# rotations, provided the calling identity has the required permissions.
#
# The steps, in order:
#   1. Find the web app and its slots, and which of them hold the Key Vault reference
#      MICROSOFT_PROVIDER_AUTHENTICATION_SECRET to this vault's secret. Production must.
#   2. Add a password to the app registration and write its value to Key Vault as a
#      new version of the secret (if that write fails, the password is removed again).
#   3. Show Entra accepts the new password with a client-credentials token request,
#      retried while the password propagates. The token is discarded unread.
#   4. Ask App Service to refresh its Key Vault references on every target holding the
#      reference, then poll each until the reference has resolved and reports the new
#      secret version as its active version.
#   5. Only then remove every other password, and check that exactly one is left, the new one.
# If step 3 or 4 fails or times out, nothing is removed: the run fails with the steps to
# finish by hand, and the older passwords stay so the site keeps signing people in.
#
# The calling identity needs:
#   - Owner of the target app registration (for Add-MgApplicationPassword /
#     Remove-MgApplicationPassword) OR Application.ReadWrite.OwnedBy as a
#     Graph app role
#   - Permission to write a secret through Azure Resource Manager
#     (Microsoft.KeyVault/vaults/secrets/write, which Contributor on the
#     resource group includes). The vault denies public network access, so
#     the secret is written through the management API, the same route the
#     Bicep deployment uses, and never through the vault's own endpoint,
#     which a GitHub runner cannot reach.
#   - Permission to list the web app and its slots and to read and refresh their Key
#     Vault references (Microsoft.Web/sites/read, Microsoft.Web/sites/slots/read and the
#     Microsoft.Web/sites/config/* and Microsoft.Web/sites/slots/config/* actions), which
#     Contributor on the resource group also includes.
#
# All of these are granted to the booktracker-ci OIDC service principal by
# infra/setup-github-oidc.ps1.
#
# Nothing identifying is printed: the workflow's log is public, so the script never
# writes the vault's name, the site's name, the app registration's ids, the tenant, the
# subscription, a resource path or a secret version, only the passwords' display names
# (easyauth-<date>), slot names, statuses and counts.

[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $TenantId,
    [Parameter(Mandatory)] [string] $SubscriptionId,
    [Parameter(Mandatory)] [string] $ResourceGroupName,
    [string] $AppRegistrationDisplayName = 'Library-Patrons',
    [string] $KeyVaultName = '',
    [string] $KeyVaultSecretName = 'AuthClientSecret',
    [int] $SecretLifetimeYears = 2
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

Import-Module (Join-Path $PSScriptRoot 'EasyAuthRotation.psm1') -Force

$AuthSettingName = 'MICROSOFT_PROVIDER_AUTHENTICATION_SECRET'
$WebApiVersion = '2022-03-01'
$EntraAttempts = 18          # 18 x 10 s: about 3 minutes for the new password to propagate
$EntraIntervalSeconds = 10
$PickupAttempts = 20         # 20 x 15 s: about 5 minutes for App Service to take the new version
$PickupIntervalSeconds = 15
$RefreshAgainAtAttempt = 10  # ask for the refresh once more halfway through

# ---- Helper: remove a password, waiting out Entra's write contention ---------
# Entra answers 409 Directory_ConcurrencyViolation ("concurrent requests being
# made to the tenant; wait briefly and retry") when an app registration is
# changed again within a second or two of its last change, which is exactly
# what this script does: it adds a password, then removes others. So every
# removal waits and retries on that answer; any other error stops at once.
function Remove-AppPasswordWithRetry {
    param(
        [Parameter(Mandatory)] [string] $ApplicationId,
        [Parameter(Mandatory)] [string] $KeyId,
        [int] $MaxAttempts = 6
    )
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        try {
            Remove-MgApplicationPassword -ApplicationId $ApplicationId -KeyId $KeyId
            return
        }
        catch {
            $text = "$_"
            $isContention = $text -match 'ConcurrencyViolation' -or $text -match 'concurrent requests' -or $text -match '409'
            if (-not $isContention -or $attempt -eq $MaxAttempts) { throw }
            $wait = 5 * $attempt
            Write-Host "    Entra is still settling (attempt $attempt of $MaxAttempts); waiting $wait s..."
            Start-Sleep -Seconds $wait
        }
    }
}

# ---- Helpers: Azure Resource Manager calls -----------------------------------
# Every call goes through Invoke-AzRestMethod (Az.Accounts). A call that fails before
# returning a status is reported without its exception text, which can carry the path.
function Invoke-Arm {
    param(
        [Parameter(Mandatory)] [string] $Method,
        [Parameter(Mandatory)] [string] $Path,
        [string] $Payload
    )
    $request = @{ Method = $Method; Path = $Path }
    if ($Payload) { $request.Payload = $Payload }
    try { Invoke-AzRestMethod @request }
    catch { throw "An Azure Resource Manager $Method request failed before returning a status." }
}

function Get-ArmErrorCode {
    # Only the error code: the body names the resources and their paths.
    param($Response)
    $code = 'unknown'
    try { $code = ($Response.Content | ConvertFrom-Json).error.code } catch { }
    if ("$code" -notmatch '^[A-Za-z0-9_.]{1,80}$') { $code = 'unknown' }
    $code
}

function Get-AuthSecretReference {
    # The ApiKVReference for the auth secret setting on a site or slot, with its HTTP status.
    param([Parameter(Mandatory)] [string] $ResourceId)
    $r = Invoke-Arm -Method GET -Path "$ResourceId/config/configreferences/appsettings/${AuthSettingName}?api-version=$WebApiVersion"
    $body = $null
    if ($r.StatusCode -eq 200) { $body = $r.Content | ConvertFrom-Json }
    [pscustomobject]@{ StatusCode = $r.StatusCode; Body = $body }
}

function Request-ReferenceRefresh {
    # Asks App Service to re-read the Key Vault references on one site or slot.
    # Returns $null on success, or a description of the failure.
    param([Parameter(Mandatory)] $Target)
    $r = Invoke-Arm -Method POST -Path "$($Target.Id)/config/configreferences/appsettings/refresh?api-version=$WebApiVersion"
    if ($r.StatusCode -ge 200 -and $r.StatusCode -lt 300) { return $null }
    "HTTP $($r.StatusCode) ($(Get-ArmErrorCode $r))"
}

function Get-SafeStatus {
    # A reference's ResolveStatus, printable only when it is a plain enum name.
    param($Reference)
    $status = "$($Reference.properties.status)"
    if ($status -match '^[A-Za-z]{1,40}$') { return $status }
    'unknown'
}

# ---- Helper: stop without removing anything ----------------------------------
function Stop-RotationFailClosed {
    param([Parameter(Mandatory)] [string] $Reason)
    Write-Host "::error::$Reason No password was removed: the older passwords are still on the app registration, and the site may still be using one of them."
    Write-Host "::error::To finish by hand: Azure Portal -> App Service -> the site and each of its deployment slots -> Settings -> Environment variables -> 'Refresh Key Vault references', and check that $AuthSettingName shows the new secret version. If a slot will not move, restarting that slot makes it read the vault again (a short outage for that slot). Then run this rotation again, which removes the older passwords once the site is confirmed on its new one, or remove them by hand on the app registration (Certificates & secrets), keeping the newest."
    throw "Rotation stopped before removing any password: $Reason"
}

# ---- Discover Key Vault name if not supplied --------------------------------
# Single KV per RG by convention (matches the Bicep). Fail loudly if we find
# zero or more than one so the caller is forced to disambiguate.
if ([string]::IsNullOrEmpty($KeyVaultName)) {
    Write-Host "Discovering the Key Vault in the resource group..."
    $kvs = Get-AzKeyVault -ResourceGroupName $ResourceGroupName
    if ($null -eq $kvs -or $kvs.Count -eq 0) {
        throw "No Key Vault found in the resource group. Pass -KeyVaultName explicitly."
    }
    if ($kvs.Count -gt 1) {
        throw "Expected exactly one Key Vault in the resource group, found $($kvs.Count). Pass -KeyVaultName explicitly."
    }
    $KeyVaultName = $kvs[0].VaultName
    Write-Host "  Found it."
}

# ---- Discover the web app, its slots, and which hold the reference ----------
# Single web app per RG by convention (matches the Bicep); zero or more than one
# fails loudly. This runs before anything changes, so a failure here leaves the
# app registration and the vault as they were.
Write-Host "Discovering the web app and its slots in the resource group..."
$sitesResponse = Invoke-Arm -Method GET -Path "/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroupName/providers/Microsoft.Web/sites?api-version=$WebApiVersion"
if ($sitesResponse.StatusCode -ne 200) {
    throw "Listing the web apps in the resource group returned HTTP $($sitesResponse.StatusCode) ($(Get-ArmErrorCode $sitesResponse))."
}
$sites = @(($sitesResponse.Content | ConvertFrom-Json).value | Where-Object { $_ })
if ($sites.Count -ne 1) {
    throw "Expected exactly one web app in the resource group, found $($sites.Count)."
}
$site = $sites[0]

$targets = [System.Collections.Generic.List[object]]::new()
$targets.Add([pscustomobject]@{ Label = 'production'; Id = $site.id; IsProduction = $true })
$slotsResponse = Invoke-Arm -Method GET -Path "$($site.id)/slots?api-version=$WebApiVersion"
if ($slotsResponse.StatusCode -ne 200) {
    throw "Listing the web app's slots returned HTTP $($slotsResponse.StatusCode) ($(Get-ArmErrorCode $slotsResponse))."
}
foreach ($slot in @(($slotsResponse.Content | ConvertFrom-Json).value | Where-Object { $_ })) {
    # A slot's name comes back as <site>/<slot>; only the slot part is printed.
    $slotName = ("$($slot.name)" -split '/')[-1]
    $targets.Add([pscustomobject]@{ Label = "slot $slotName"; Id = $slot.id; IsProduction = $false })
}
Write-Host "  Found it, with $($targets.Count - 1) slot(s)."

$holding = @(foreach ($t in $targets) {
    $ref = Get-AuthSecretReference -ResourceId $t.Id
    if ($ref.StatusCode -eq 404) {
        Write-Host "  $($t.Label): has no Key Vault reference for $AuthSettingName; skipped."
        continue
    }
    if ($ref.StatusCode -ne 200) {
        throw "Reading the $AuthSettingName reference on $($t.Label) returned HTTP $($ref.StatusCode)."
    }
    if (-not (Test-ReferenceHeld -Reference $ref.Body -VaultName $KeyVaultName -SecretName $KeyVaultSecretName)) {
        Write-Host "  $($t.Label): its $AuthSettingName reference points at another vault or secret; skipped."
        continue
    }
    Write-Host "  $($t.Label): holds the reference."
    $t
})
if (-not ($holding | Where-Object IsProduction)) {
    throw "The production site does not hold a Key Vault reference for $AuthSettingName to '$KeyVaultSecretName' in this vault, so a rotation could not be confirmed. Nothing was changed."
}

# ---- Connect to Microsoft Graph using the existing Azure auth session -------
# azure/login@v2 logs us in to ARM; Graph is a separate endpoint so we exchange
# the session for a Graph access token and feed it to Connect-MgGraph.
Write-Host "Connecting to Microsoft Graph..."
$graphTokenJson = az account get-access-token --resource https://graph.microsoft.com --output json | ConvertFrom-Json
if (-not $graphTokenJson.accessToken) {
    throw "Could not acquire a Microsoft Graph access token via 'az'. Ensure you ran 'azure/login@v2' / 'Connect-AzAccount' before this script."
}
$graphToken = ConvertTo-SecureString $graphTokenJson.accessToken -AsPlainText -Force
Connect-MgGraph -AccessToken $graphToken -NoWelcome

# ---- Find the target app registration ---------------------------------------
Write-Host "Finding the app registration..."
$app = Get-MgApplication -Filter "displayName eq '$AppRegistrationDisplayName'" -ConsistencyLevel eventual -CountVariable c | Select-Object -First 1
if (-not $app) {
    throw "The app registration was not found (check the AppRegistrationDisplayName parameter)."
}
Write-Host "  Found it."

# ---- Add a fresh password ---------------------------------------------------
$displayName = "easyauth-$(Get-Date -Format yyyyMMdd)"
$endDate = (Get-Date).ToUniversalTime().AddYears($SecretLifetimeYears)
Write-Host "Adding password '$displayName' (expires $($endDate.ToString('yyyy-MM-dd')))..."
$newPwd = Add-MgApplicationPassword -ApplicationId $app.Id -PasswordCredential @{
    DisplayName = $displayName
    EndDateTime = $endDate
}
$newKeyId = "$($newPwd.KeyId)"

# ---- Write the new secret value to Key Vault --------------------------------
# Through Azure Resource Manager, not the vault's data plane (see the header).
# If the write fails for any reason, the password just added is removed again
# before the script stops: a password whose value is held nowhere must never be
# left on the app registration.
Write-Host "Writing the new secret to Key Vault as '$KeyVaultSecretName' (via Azure Resource Manager)..."
try {
    $secretPath = "/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroupName/providers/Microsoft.KeyVault/vaults/$KeyVaultName/secrets/${KeyVaultSecretName}?api-version=2023-07-01"
    $payload = @{
        properties = @{
            value      = $newPwd.SecretText
            attributes = @{
                enabled = $true
                exp     = [DateTimeOffset]::new($endDate).ToUnixTimeSeconds()
            }
        }
    } | ConvertTo-Json -Depth 5 -Compress
    $kvResponse = Invoke-AzRestMethod -Method PUT -Path $secretPath -Payload $payload
    if ($kvResponse.StatusCode -notin 200, 201) {
        # Only the status and the error code: the body names the vault and the resource path.
        $code = 'unknown'
        try { $code = ($kvResponse.Content | ConvertFrom-Json).error.code } catch { }
        throw "Key Vault secret write returned HTTP $($kvResponse.StatusCode) ($code)."
    }
}
catch {
    $writeError = $_
    Write-Host "Key Vault write failed; removing the password just added ('$displayName') so nothing is left behind..."
    try {
        Remove-AppPasswordWithRetry -ApplicationId $app.Id -KeyId $newPwd.KeyId
        Write-Host "  Removed."
    }
    catch {
        Write-Host "::error::Could not remove password '$displayName'. Delete it by hand on the app registration (Certificates & secrets) BEFORE running this again."
    }
    throw $writeError
}
Write-Host "  Written."

# ---- Show Entra accepts it, and make App Service take it ---------------------
# From here on the new value is in Key Vault, so the new password stays whatever
# happens. Any failure stops the run before a single older password is removed.
function Confirm-EntraAcceptsNewPassword {
    # A client-credentials token request with the new secret. The token is discarded at
    # once; only an OAuth error code is ever printed. Returns $null, or why it failed.
    $tokenUri = "https://login.microsoftonline.com/$TenantId/oauth2/v2.0/token"
    $form = @{
        client_id     = $app.AppId
        client_secret = $newPwd.SecretText
        scope         = 'https://graph.microsoft.com/.default'
        grant_type    = 'client_credentials'
    }
    for ($attempt = 1; $attempt -le $EntraAttempts; $attempt++) {
        try {
            $null = Invoke-RestMethod -Method Post -Uri $tokenUri -Body $form -ContentType 'application/x-www-form-urlencoded'
            Write-Host "  Entra accepts the new password."
            return $null
        }
        catch {
            $code = Get-OAuthErrorCode -Body $_.ErrorDetails.Message
        }
        Write-Host "  Entra does not accept it yet ($code; attempt $attempt of $EntraAttempts)."
        if ($attempt -lt $EntraAttempts) { Start-Sleep -Seconds $EntraIntervalSeconds }
    }
    "Entra did not accept the new password within $($EntraAttempts * $EntraIntervalSeconds) s."
}

function Wait-ForReferencePickup {
    # Polls each target until its reference has resolved on the new secret version.
    # Returns $null when every target is confirmed, or why it failed.
    param([Parameter(Mandatory)] [object[]] $Targets, [Parameter(Mandatory)] [string] $NewVersion)
    $pending = [System.Collections.Generic.List[object]]::new()
    foreach ($t in $Targets) { $pending.Add($t) }
    for ($attempt = 1; $attempt -le $PickupAttempts; $attempt++) {
        Start-Sleep -Seconds $PickupIntervalSeconds
        foreach ($t in @($pending)) {
            $ref = Get-AuthSecretReference -ResourceId $t.Id
            if ($ref.StatusCode -ne 200) {
                Write-Host "  $($t.Label): could not read the reference (HTTP $($ref.StatusCode); attempt $attempt of $PickupAttempts)."
            }
            elseif (Test-ReferenceConfirmed -Reference $ref.Body -NewVersion $NewVersion) {
                Write-Host "  $($t.Label): confirmed on the new secret."
                [void]$pending.Remove($t)
            }
            elseif ((Get-SafeStatus $ref.Body) -ne 'Resolved') {
                Write-Host "  $($t.Label): not resolved yet (status $(Get-SafeStatus $ref.Body); attempt $attempt of $PickupAttempts)."
            }
            elseif ([string]::IsNullOrEmpty($ref.Body.properties.activeVersion)) {
                Write-Host "  $($t.Label): resolved, but reports no active version (attempt $attempt of $PickupAttempts)."
            }
            else {
                Write-Host "  $($t.Label): still on an older version (attempt $attempt of $PickupAttempts)."
            }
        }
        if ($pending.Count -eq 0) { return $null }
        if ($attempt -eq $RefreshAgainAtAttempt) {
            foreach ($t in @($pending)) {
                $err = Request-ReferenceRefresh -Target $t
                if ($err) { return "The second refresh request on $($t.Label) returned $err." }
                Write-Host "  $($t.Label): refresh requested again."
            }
        }
    }
    "Timed out after $($PickupAttempts * $PickupIntervalSeconds) s waiting for $(($pending | ForEach-Object Label) -join ', ') to take the new secret."
}

$failure = $null
$secretVersion = $null
try {
    $secretVersion = Get-SecretVersionFromUri -SecretUriWithVersion (($kvResponse.Content | ConvertFrom-Json).properties.secretUriWithVersion)
}
catch {
    $failure = 'The new secret version could not be read from the Key Vault response, so App Service taking it could not be confirmed.'
}
try {
    if (-not $failure) { Write-Host "Checking that Entra accepts the new password..." }
    if (-not $failure) { $failure = Confirm-EntraAcceptsNewPassword }

    if (-not $failure) {
        Write-Host "Asking App Service to refresh its Key Vault references..."
        foreach ($t in $holding) {
            $err = Request-ReferenceRefresh -Target $t
            if ($err) { $failure = "The refresh request on $($t.Label) returned $err."; break }
            Write-Host "  $($t.Label): refresh requested."
        }
    }

    if (-not $failure) {
        Write-Host "Waiting for App Service to take the new secret..."
        $failure = Wait-ForReferencePickup -Targets $holding -NewVersion $secretVersion
    }
}
catch {
    # Only the kind of error: its text can carry a path, a name or a body.
    $failure = "An unexpected error ($($_.Exception.GetType().Name)) stopped the checks."
}
if ($failure) { Stop-RotationFailClosed -Reason $failure }
$pickupConfirmed = -not $failure

# ---- Remove every other password, one at a time ------------------------------
# Every password but the new one goes, one by one, each removal confirmed before the
# next. The new password is kept by its KeyId, not by sorting or position: Graph can
# return the application without it for a few seconds after the add.
function Get-AppPasswords {
    param([Parameter(Mandatory)] [string] $ApplicationId)
    @((Get-MgApplication -ApplicationId $ApplicationId).PasswordCredentials)
}

function Wait-ForPasswordState {
    # Polls until the predicate holds for the application's passwords; returns them.
    param(
        [Parameter(Mandatory)] [string] $ApplicationId,
        [Parameter(Mandatory)] [scriptblock] $Until,
        [Parameter(Mandatory)] [string] $What,
        [int] $MaxAttempts = 12
    )
    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        $passwords = Get-AppPasswords -ApplicationId $ApplicationId
        if (& $Until $passwords) { return $passwords }
        Start-Sleep -Seconds 5
    }
    throw "Timed out after $($MaxAttempts * 5) s waiting for: $What."
}

Write-Host "Removing every password other than the new one..."
$current = Wait-ForPasswordState -ApplicationId $app.Id -What "the new password to appear" -Until {
    param($p) $p.KeyId -contains $newPwd.KeyId
}
$toDelete = @(Get-PasswordsToRemove -Passwords $current -NewKeyId $newKeyId -PickupConfirmed $pickupConfirmed)

$removed = 0
foreach ($cred in $toDelete) {
    Write-Host "  Removing '$($cred.DisplayName)' (start $($cred.StartDateTime.ToString('yyyy-MM-dd')))..."
    Remove-AppPasswordWithRetry -ApplicationId $app.Id -KeyId $cred.KeyId
    $keyId = $cred.KeyId
    Wait-ForPasswordState -ApplicationId $app.Id -What "'$($cred.DisplayName)' to be gone" -Until {
        param($p) $p.KeyId -notcontains $keyId
    } | Out-Null
    $removed++
    Write-Host "    Confirmed removed."
}

# The end state must be exactly one password, the new one; anything else fails the run.
try {
    $final = Wait-ForPasswordState -ApplicationId $app.Id -What "exactly one password, the new one" -MaxAttempts 6 -Until {
        param($p) Test-FinalPasswordState -Passwords $p -NewKeyId $newKeyId
    }
}
catch {
    $final = Get-AppPasswords -ApplicationId $app.Id
    $names = (@($final) | ForEach-Object DisplayName) -join ', '
    throw "After removing, the app registration holds $(@($final).Count) password(s) ($names); expected exactly one, the new password."
}

Write-Host ""
Write-Host "Removed $removed; one password remains:"
foreach ($cred in @($final)) {
    Write-Host "  $($cred.DisplayName): start $($cred.StartDateTime.ToString('yyyy-MM-dd')), expires $($cred.EndDateTime.ToString('yyyy-MM-dd'))"
}

Write-Host ""
Write-Host "Done. Entra accepts the new password, and $(($holding | ForEach-Object Label) -join ' and ') confirmed on the new secret version before the older passwords were removed."
