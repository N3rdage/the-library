# Pester 5 tests for infra/ApiKeySecret.psm1, the decision logic of
# infra/set-api-key.ps1. Run from the repo root:
#   Invoke-Pester .\infra\tests\ApiKeySecret.Tests.ps1

BeforeAll {
    Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'ApiKeySecret.psm1') -Force

    function New-Reference($Status = 'Resolved', $ActiveVersion = 'v2') {
        [pscustomobject]@{
            properties = [pscustomobject]@{ status = $Status; activeVersion = $ActiveVersion }
        }
    }
}

Describe 'Resolve-ApiKeySecret' {
    It 'resolves the Anthropic selector' {
        $r = Resolve-ApiKeySecret -Name 'Anthropic'
        $r.SecretName | Should -Be 'AIAnthropicApiKey'
        $r.SettingName | Should -Be 'AI__Anthropic__ApiKey'
    }
    It 'resolves the Trove selector' {
        $r = Resolve-ApiKeySecret -Name 'Trove'
        $r.SecretName | Should -Be 'TroveApiKey'
        $r.SettingName | Should -Be 'Trove__ApiKey'
    }
    It 'resolves both secret names' {
        (Resolve-ApiKeySecret -Name 'AIAnthropicApiKey').Selector | Should -Be 'Anthropic'
        (Resolve-ApiKeySecret -Name 'TroveApiKey').Selector | Should -Be 'Trove'
    }
    It 'ignores the case of a selector' {
        (Resolve-ApiKeySecret -Name 'anthropic').SecretName | Should -Be 'AIAnthropicApiKey'
        (Resolve-ApiKeySecret -Name 'TROVE').SecretName | Should -Be 'TroveApiKey'
    }
    It 'refuses every other secret' {
        { Resolve-ApiKeySecret -Name 'AuthClientSecret' } | Should -Throw
        { Resolve-ApiKeySecret -Name 'AIAzureOpenAIApiKey' } | Should -Throw
        { Resolve-ApiKeySecret -Name 'CoverStorageConnectionString' } | Should -Throw
        { Resolve-ApiKeySecret -Name 'SomethingElse' } | Should -Throw
    }
    It 'refuses an empty name' {
        { Resolve-ApiKeySecret -Name '' } | Should -Throw
        { Resolve-ApiKeySecret -Name $null } | Should -Throw
    }
    It 'does not echo the refused name' {
        $message = try { Resolve-ApiKeySecret -Name 'sk-ant-not-a-name'; '' } catch { $_.Exception.Message }
        $message | Should -Not -BeNullOrEmpty
        $message | Should -Not -Match 'sk-ant-not-a-name'
    }
}

Describe 'Get-SlotKeyStatus' {
    It 'says a resolved reference resolves, whatever active version it reports' {
        Get-SlotKeyStatus -StatusCode 200 -Reference (New-Reference 'Resolved' 'v2') | Should -Be 'reference resolved'
        Get-SlotKeyStatus -StatusCode 200 -Reference (New-Reference 'Resolved' '') | Should -Be 'reference resolved'
        Get-SlotKeyStatus -StatusCode 200 -Reference (New-Reference 'Resolved' $null) | Should -Be 'reference resolved'
    }
    It 'reports an unresolved reference with its status' {
        Get-SlotKeyStatus -StatusCode 200 -Reference (New-Reference 'Initialized' $null) | Should -Be 'not resolved (status Initialized)'
    }
    It 'reports a missing reference' {
        Get-SlotKeyStatus -StatusCode 404 -Reference $null | Should -Be 'has no reference for this key'
    }
    It 'prints an odd status as unknown, never raw' {
        Get-SlotKeyStatus -StatusCode 200 -Reference (New-Reference 'https://kv-test/secrets/x' $null) | Should -Be 'not resolved (status unknown)'
    }
    It 'never includes a version in its output' {
        $text = Get-SlotKeyStatus -StatusCode 200 -Reference (New-Reference 'Resolved' 'oldversion111')
        $text | Should -Not -Match 'oldversion111'
    }
}

Describe 'Get-SecretPayload' {
    It 'builds a payload that carries the value in properties.value' {
        $json = Get-SecretPayload -Value 'the-test-value'
        ($json | ConvertFrom-Json).properties.value | Should -Be 'the-test-value'
    }
    It 'refuses an empty value' {
        { Get-SecretPayload -Value '' } | Should -Throw
    }
    It 'returns the payload and writes nothing else to the information stream' {
        $info = Get-SecretPayload -Value 'the-test-value' 6>&1 | Where-Object { $_ -is [System.Management.Automation.InformationRecord] }
        $info | Should -BeNullOrEmpty
    }
}
