# Decision logic for infra/rotate-easy-auth-secret.ps1, kept free of Azure and Graph
# calls so infra/tests/EasyAuthRotation.Tests.ps1 can exercise it with plain data.
#
# Nothing here writes to the host: the values these functions see (secret versions,
# vault names) must never reach the public workflow log, so error messages name the
# problem and never the value.

function Get-SecretVersionFromUri {
    # The version is the last path segment of a Key Vault secretUriWithVersion,
    # https://<vault>/secrets/<name>/<version>, with or without a trailing slash.
    param([string] $SecretUriWithVersion)
    if ([string]::IsNullOrWhiteSpace($SecretUriWithVersion)) {
        throw 'The Key Vault response carried no secretUriWithVersion.'
    }
    $parts = @($SecretUriWithVersion.TrimEnd('/') -split '/' | Where-Object { $_ -ne '' })
    if ($parts.Count -lt 3 -or $parts[-3] -ne 'secrets') {
        throw 'The Key Vault secretUriWithVersion does not end in /secrets/<name>/<version>.'
    }
    $parts[-1]
}

function Test-ReferenceHeld {
    # True when an ApiKVReference (the body of GET .../config/configreferences/appsettings/<name>)
    # points at the given vault and secret. Names compare case-insensitively.
    param(
        $Reference,
        [Parameter(Mandatory)] [string] $VaultName,
        [Parameter(Mandatory)] [string] $SecretName
    )
    $p = $Reference.properties
    if ($null -eq $p) { return $false }
    if ([string]::IsNullOrEmpty($p.vaultName) -or [string]::IsNullOrEmpty($p.secretName)) { return $false }
    ([string]$p.vaultName -ieq $VaultName) -and ([string]$p.secretName -ieq $SecretName)
}

function Test-ReferenceConfirmed {
    # True when the reference reads Resolved. A versionless Key Vault reference (what
    # app-config.bicep writes) reports an empty activeVersion even when healthy, so empty
    # or null counts as confirmed once Resolved; a non-empty activeVersion must still be
    # the new version. This does not prove the running app has re-read the setting.
    param(
        $Reference,
        [string] $NewVersion
    )
    if ([string]::IsNullOrEmpty($NewVersion)) { return $false }
    $p = $Reference.properties
    if ($null -eq $p) { return $false }
    if ([string]$p.status -ine 'Resolved') { return $false }
    if ([string]::IsNullOrEmpty($p.activeVersion)) { return $true }
    [string]$p.activeVersion -ieq $NewVersion
}

function Get-PasswordsToRemove {
    # Every password other than the new one, but only once the new one is confirmed in
    # use; nothing at all otherwise. The new password is excluded by its KeyId, never by
    # sorting, so a list from Graph that lags and lacks it still never yields it.
    # Callers wrap the result in @(): an empty answer comes back as nothing.
    param(
        [object[]] $Passwords,
        [Parameter(Mandatory)] [string] $NewKeyId,
        [Parameter(Mandatory)] [bool] $PickupConfirmed
    )
    if ([string]::IsNullOrWhiteSpace($NewKeyId)) { throw 'The new password has no KeyId.' }
    if (-not $PickupConfirmed) { return }
    @($Passwords | Where-Object { $null -ne $_ -and "$($_.KeyId)" -ine $NewKeyId })
}

function Test-FinalPasswordState {
    # The end state: exactly one password on the app registration, the new one.
    param(
        [object[]] $Passwords,
        [Parameter(Mandatory)] [string] $NewKeyId
    )
    $list = @($Passwords | Where-Object { $null -ne $_ })
    $list.Count -eq 1 -and "$($list[0].KeyId)" -ieq $NewKeyId
}

function Get-OAuthErrorCode {
    # The OAuth "error" field of a token endpoint response body, and nothing else: only a
    # plain code such as invalid_client is returned, anything else becomes 'unknown'.
    param([string] $Body)
    $code = $null
    try { $code = [string]($Body | ConvertFrom-Json -ErrorAction Stop).error } catch { }
    if ($code -match '^[a-z_]{1,64}$') { return $code }
    'unknown'
}

Export-ModuleMember -Function Get-SecretVersionFromUri, Test-ReferenceHeld, Test-ReferenceConfirmed,
    Get-PasswordsToRemove, Test-FinalPasswordState, Get-OAuthErrorCode
