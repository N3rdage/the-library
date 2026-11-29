# Azure Resource Manager helpers shared by infra/rotate-easy-auth-secret.ps1 and
# infra/set-api-key.ps1. Every call goes through Invoke-AzRestMethod (Az.Accounts),
# so the caller must already be signed in.
#
# Nothing here writes to the host, and no message carries a path, a name or a body.

$script:WebApiVersion = '2022-03-01'

# ---- Helpers: Azure Resource Manager calls -----------------------------------
# A call that fails before returning a status is reported without its exception text,
# which can carry the path.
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

function Request-ReferenceRefresh {
    # Asks App Service to re-read the Key Vault references on one site or slot.
    # Returns $null on success, or a description of the failure.
    param([Parameter(Mandatory)] $Target)
    $r = Invoke-Arm -Method POST -Path "$($Target.Id)/config/configreferences/appsettings/refresh?api-version=$script:WebApiVersion"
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

Export-ModuleMember -Function Invoke-Arm, Get-ArmErrorCode, Request-ReferenceRefresh, Get-SafeStatus
