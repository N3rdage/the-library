# Pester 5 tests for infra/EasyAuthRotation.psm1, the decision logic of
# infra/rotate-easy-auth-secret.ps1. Run from the repo root:
#   Invoke-Pester .\infra\tests\EasyAuthRotation.Tests.ps1

BeforeAll {
    Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'EasyAuthRotation.psm1') -Force

    function New-Password([string] $KeyId, [string] $Name = 'easyauth-x') {
        [pscustomobject]@{ KeyId = [guid]$KeyId; DisplayName = $Name }
    }
    function New-Reference($Status = 'Resolved', $ActiveVersion = 'v2', $Vault = 'kv-test', $Secret = 'AuthClientSecret') {
        [pscustomobject]@{
            properties = [pscustomobject]@{
                status        = $Status
                vaultName     = $Vault
                secretName    = $Secret
                secretVersion = $null
                activeVersion = $ActiveVersion
            }
        }
    }

    $script:newId = '11111111-1111-1111-1111-111111111111'
    $script:oldA = '22222222-2222-2222-2222-222222222222'
    $script:oldB = '33333333-3333-3333-3333-333333333333'
}

Describe 'Get-SecretVersionFromUri' {
    It 'returns the last segment' {
        Get-SecretVersionFromUri 'https://kv-test.vault.azure.net/secrets/AuthClientSecret/abc123' | Should -Be 'abc123'
    }
    It 'returns the last segment when the URI ends in a slash' {
        Get-SecretVersionFromUri 'https://kv-test.vault.azure.net/secrets/AuthClientSecret/abc123/' | Should -Be 'abc123'
    }
    It 'throws on an empty value' {
        { Get-SecretVersionFromUri '' } | Should -Throw
        { Get-SecretVersionFromUri $null } | Should -Throw
    }
    It 'throws on a versionless URI rather than returning the secret name' {
        { Get-SecretVersionFromUri 'https://kv-test.vault.azure.net/secrets/AuthClientSecret/' } | Should -Throw
    }
}

Describe 'Test-ReferenceHeld' {
    It 'holds when vault and secret match, ignoring case' {
        Test-ReferenceHeld -Reference (New-Reference -Vault 'KV-Test' -Secret 'authclientsecret') -VaultName 'kv-test' -SecretName 'AuthClientSecret' | Should -BeTrue
    }
    It 'does not hold a reference to a different secret' {
        Test-ReferenceHeld -Reference (New-Reference -Secret 'OtherSecret') -VaultName 'kv-test' -SecretName 'AuthClientSecret' | Should -BeFalse
    }
    It 'does not hold a reference to a different vault' {
        Test-ReferenceHeld -Reference (New-Reference -Vault 'kv-other') -VaultName 'kv-test' -SecretName 'AuthClientSecret' | Should -BeFalse
    }
    It 'does not hold when the names are missing or there is no reference' {
        Test-ReferenceHeld -Reference (New-Reference -Vault $null) -VaultName 'kv-test' -SecretName 'AuthClientSecret' | Should -BeFalse
        Test-ReferenceHeld -Reference $null -VaultName 'kv-test' -SecretName 'AuthClientSecret' | Should -BeFalse
    }
}

Describe 'Test-ReferenceConfirmed' {
    It 'confirms when resolved on the new version, ignoring case' {
        Test-ReferenceConfirmed -Reference (New-Reference -ActiveVersion 'ABC123') -NewVersion 'abc123' | Should -BeTrue
    }
    It 'does not confirm an older active version' {
        Test-ReferenceConfirmed -Reference (New-Reference -ActiveVersion 'old999') -NewVersion 'abc123' | Should -BeFalse
    }
    It 'does not confirm an empty or missing active version' {
        Test-ReferenceConfirmed -Reference (New-Reference -ActiveVersion '') -NewVersion 'abc123' | Should -BeFalse
        Test-ReferenceConfirmed -Reference (New-Reference -ActiveVersion $null) -NewVersion 'abc123' | Should -BeFalse
    }
    It 'does not confirm when the new version is empty, even if the active version is too' {
        Test-ReferenceConfirmed -Reference (New-Reference -ActiveVersion '') -NewVersion '' | Should -BeFalse
    }
    It 'does not confirm a status other than Resolved, even on the new version' -ForEach @(
        @{ Status = 'Initialized' }, @{ Status = 'InvalidSyntax' }, @{ Status = 'SecretNotFound' }, @{ Status = $null }
    ) {
        Test-ReferenceConfirmed -Reference (New-Reference -Status $Status -ActiveVersion 'abc123') -NewVersion 'abc123' | Should -BeFalse
    }
    It 'does not confirm without a reference' {
        Test-ReferenceConfirmed -Reference $null -NewVersion 'abc123' | Should -BeFalse
    }
}

Describe 'Get-PasswordsToRemove' {
    It 'removes nothing without confirmation' {
        $passwords = @((New-Password $newId), (New-Password $oldA), (New-Password $oldB))
        @(Get-PasswordsToRemove -Passwords $passwords -NewKeyId $newId -PickupConfirmed $false).Count | Should -Be 0
    }
    It 'removes every password but the new one with confirmation' {
        $passwords = @((New-Password $oldA), (New-Password $newId), (New-Password $oldB))
        $result = @(Get-PasswordsToRemove -Passwords $passwords -NewKeyId $newId -PickupConfirmed $true)
        $result.Count | Should -Be 2
        (@($result | ForEach-Object { "$($_.KeyId)" }) -join ',') | Should -Be "$oldA,$oldB"
    }
    It 'matches the new KeyId whatever its case' {
        $passwords = @((New-Password $newId), (New-Password $oldA))
        $result = @(Get-PasswordsToRemove -Passwords $passwords -NewKeyId $newId.ToUpperInvariant() -PickupConfirmed $true)
        (@($result | ForEach-Object { "$($_.KeyId)" }) -join ',') | Should -Be $oldA
    }
    It 'never returns the new key when the list from Graph lags and lacks it' {
        $passwords = @((New-Password $oldA), (New-Password $oldB))
        $result = @(Get-PasswordsToRemove -Passwords $passwords -NewKeyId $newId -PickupConfirmed $true)
        @($result | ForEach-Object { "$($_.KeyId)" }) | Should -Not -Contain $newId
        $result.Count | Should -Be 2
    }
    It 'removes nothing when the new one is the only password' {
        @(Get-PasswordsToRemove -Passwords @((New-Password $newId)) -NewKeyId $newId -PickupConfirmed $true).Count | Should -Be 0
    }
    It 'throws when the new KeyId is empty, rather than treating every password as other' {
        { Get-PasswordsToRemove -Passwords @((New-Password $oldA)) -NewKeyId '' -PickupConfirmed $true } | Should -Throw
    }
}

Describe 'Test-FinalPasswordState' {
    It 'passes with exactly the new password' {
        Test-FinalPasswordState -Passwords @((New-Password $newId)) -NewKeyId $newId | Should -BeTrue
    }
    It 'fails when an older password remains' {
        Test-FinalPasswordState -Passwords @((New-Password $newId), (New-Password $oldA)) -NewKeyId $newId | Should -BeFalse
    }
    It 'fails when the one password left is not the new one' {
        Test-FinalPasswordState -Passwords @((New-Password $oldA)) -NewKeyId $newId | Should -BeFalse
    }
    It 'fails with no passwords' {
        Test-FinalPasswordState -Passwords @() -NewKeyId $newId | Should -BeFalse
        Test-FinalPasswordState -Passwords $null -NewKeyId $newId | Should -BeFalse
    }
}

Describe 'Get-OAuthErrorCode' {
    It 'returns a plain OAuth error code' {
        Get-OAuthErrorCode '{"error":"invalid_client","error_description":"AADSTS7000215: Invalid client secret provided."}' | Should -Be 'invalid_client'
    }
    It 'returns unknown for a body that is not JSON or has no plain code' {
        Get-OAuthErrorCode 'not json' | Should -Be 'unknown'
        Get-OAuthErrorCode '' | Should -Be 'unknown'
        Get-OAuthErrorCode '{"error":"AADSTS7000215: something longer"}' | Should -Be 'unknown'
    }
}
