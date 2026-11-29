# Decision logic for infra/set-api-key.ps1, kept free of Azure calls so
# infra/tests/ApiKeySecret.Tests.ps1 can exercise it with plain data.
#
# Nothing here writes to the host: error messages name the problem and never a value.

Import-Module (Join-Path $PSScriptRoot 'EasyAuthRotation.psm1')

# The only keys the script may touch: friendly selector, Key Vault secret name, app setting.
$script:AllowedKeys = @(
    [pscustomobject]@{ Selector = 'Anthropic'; SecretName = 'AIAnthropicApiKey'; SettingName = 'AI__Anthropic__ApiKey' }
    [pscustomobject]@{ Selector = 'Trove'; SecretName = 'TroveApiKey'; SettingName = 'Trove__ApiKey' }
)

function Resolve-ApiKeySecret {
    # A selector (Anthropic, Trove) or a secret name (AIAnthropicApiKey, TroveApiKey), compared
    # case-insensitively, to its Selector, SecretName and SettingName. Throws on anything else.
    param([string] $Name)
    $match = @($script:AllowedKeys | Where-Object { $_.Selector -ieq $Name -or $_.SecretName -ieq $Name })
    if ([string]::IsNullOrWhiteSpace($Name) -or $match.Count -ne 1) {
        throw 'That is not one of the keys this script handles (Anthropic, Trove).'
    }
    $match[0]
}

function Get-SlotKeyStatus {
    # A printable status for one site or slot, from the HTTP status of reading its
    # reference, the reference body and the secret's current version.
    param(
        [Parameter(Mandatory)] [int] $StatusCode,
        $Reference,
        [string] $CurrentVersion
    )
    if ($StatusCode -eq 404) { return 'has no reference for this key' }
    if ($StatusCode -ne 200) { return "could not read the reference (HTTP $StatusCode)" }
    if (Test-ReferenceConfirmed -Reference $Reference -NewVersion $CurrentVersion) { return 'on the current version' }
    $p = $Reference.properties
    $status = "$($p.status)"
    if ($status -ine 'Resolved') {
        if ($status -notmatch '^[A-Za-z]{1,40}$') { $status = 'unknown' }
        return "not resolved (status $status)"
    }
    if ([string]::IsNullOrEmpty($p.activeVersion)) { return 'resolved, no active version reported' }
    'on an older version'
}

function Get-SecretPayload {
    # The JSON body for writing a new secret version. The only place the value is placed
    # in text; the caller clears the result after the request.
    param([Parameter(Mandatory)] [string] $Value)
    if ([string]::IsNullOrEmpty($Value)) { throw 'The value is empty.' }
    @{ properties = @{ value = $Value } } | ConvertTo-Json -Depth 3 -Compress
}

Export-ModuleMember -Function Resolve-ApiKeySecret, Get-SlotKeyStatus, Get-SecretPayload
