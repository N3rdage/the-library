# Pester 5 tests for infra/PublicIpv4.psm1, the address lookup used by the operator scripts
# that open the Azure SQL firewall. Run from the repo root:
#   Invoke-Pester .\infra\tests\PublicIpv4.Tests.ps1

BeforeAll {
    Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'PublicIpv4.psm1') -Force
}

Describe 'Test-PublicIpv4Address' {
    It 'returns a public address unchanged' {
        Test-PublicIpv4Address '8.8.8.8' | Should -Be '8.8.8.8'
    }

    It 'trims surrounding whitespace and a trailing newline' {
        Test-PublicIpv4Address "  8.8.4.4`n" | Should -Be '8.8.4.4'
        Test-PublicIpv4Address "8.8.4.4`r`n" | Should -Be '8.8.4.4'
    }

    It 'normalises leading zeros' {
        Test-PublicIpv4Address '008.8.8.8' | Should -Be '8.8.8.8'
        Test-PublicIpv4Address '8.08.008.001' | Should -Be '8.8.8.1'
    }

    It 'accepts <Address>' -TestCases @(
        @{ Address = '223.255.255.255' }
        @{ Address = '100.63.255.255' }
        @{ Address = '100.128.0.1' }
        @{ Address = '169.253.1.1' }
        @{ Address = '172.15.0.1' }
        @{ Address = '172.32.0.1' }
        @{ Address = '192.169.1.1' }
    ) {
        Test-PublicIpv4Address $Address | Should -Be $Address
    }

    It 'rejects <Address>' -TestCases @(
        @{ Address = '256.1.1.1' }
        @{ Address = '1.1.1.256' }
        @{ Address = '0.1.2.3' }
        @{ Address = '10.0.0.1' }
        @{ Address = '127.0.0.1' }
        @{ Address = '224.0.0.1' }
        @{ Address = '255.255.255.255' }
        @{ Address = '100.64.0.1' }
        @{ Address = '100.127.255.255' }
        @{ Address = '169.254.1.1' }
        @{ Address = '172.16.0.1' }
        @{ Address = '172.31.255.255' }
        @{ Address = '192.168.1.1' }
        @{ Address = '1.2.3' }
        @{ Address = '1.2.3.4.5' }
        @{ Address = '2001:db8::1' }
        @{ Address = '::ffff:8.8.8.8' }
        @{ Address = '8.8.8.8 extra' }
        @{ Address = "8.8.8.8`n1.1.1.1" }
        @{ Address = "8.8.8.8`r`n1.1.1.1`r`n" }
        @{ Address = '1234.1.1.1' }
        @{ Address = '' }
        @{ Address = '   ' }
        @{ Address = $null }
    ) {
        Test-PublicIpv4Address $Address | Should -BeNullOrEmpty
    }
}

Describe 'Get-PublicIpv4Address' {
    It 'returns the address the lookup gives' {
        Mock Invoke-RestMethod { "203.0.113.7`n" } -ModuleName PublicIpv4
        Get-PublicIpv4Address | Should -Be '203.0.113.7'
    }

    It 'throws when the lookup gives a private address' {
        Mock Invoke-RestMethod { '10.0.0.1' } -ModuleName PublicIpv4
        { Get-PublicIpv4Address } | Should -Throw 'The address lookup did not return a single public IPv4 address.'
    }

    It 'throws when the lookup gives nothing' {
        Mock Invoke-RestMethod { $null } -ModuleName PublicIpv4
        { Get-PublicIpv4Address } | Should -Throw
    }
}
