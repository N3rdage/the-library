# Pester 5 tests for infra/SqlFirewallCleanup.psm1, the check the operator scripts make
# after removing their temporary SQL firewall rule. Only the pure command builder is
# tested; the wrapper needs Azure. Run from the repo root:
#   Invoke-Pester .\infra\tests\SqlFirewallCleanup.Tests.ps1

BeforeAll {
    Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'SqlFirewallCleanup.psm1') -Force
}

Describe 'Get-SqlFirewallCleanupCommands' {
    BeforeEach {
        $base = @{
            ResourceGroupName = 'rg-example'
            ServerName        = 'sql-example'
            RuleName          = 'temp-1234abcd'
        }
    }

    It 'returns no commands when the rule is gone and access is as it was' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Disabled' `
            -ObservedRuleNames @('other-rule') -ObservedPublicAccess 'Disabled')
        $r.Count | Should -Be 0
    }

    It 'returns no commands when access was Enabled and still is' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Enabled' `
            -ObservedRuleNames @() -ObservedPublicAccess 'Enabled')
        $r.Count | Should -Be 0
    }

    It 'returns the remove command when the rule is left' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Disabled' `
            -ObservedRuleNames @('other-rule', 'temp-1234abcd') -ObservedPublicAccess 'Disabled')
        $r.Count | Should -Be 1
        $r[0] | Should -Be "Remove-AzSqlServerFirewallRule -ResourceGroupName 'rg-example' -ServerName 'sql-example' -FirewallRuleName 'temp-1234abcd' -Force"
    }

    It 'returns the restore command when access is left Enabled but was Disabled' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Disabled' `
            -ObservedRuleNames @() -ObservedPublicAccess 'Enabled')
        $r.Count | Should -Be 1
        $r[0] | Should -Be "Set-AzSqlServer -ResourceGroupName 'rg-example' -ServerName 'sql-example' -PublicNetworkAccess 'Disabled'"
    }

    It 'returns both commands when both are left' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Disabled' `
            -ObservedRuleNames @('temp-1234abcd') -ObservedPublicAccess 'Enabled')
        $r.Count | Should -Be 2
        $r[0] | Should -BeLike 'Remove-AzSqlServerFirewallRule *'
        $r[1] | Should -BeLike 'Set-AzSqlServer *'
    }

    It 'escapes single quotes in the values' {
        $odd = @{ ResourceGroupName = "rg'example"; ServerName = "sql'example"; RuleName = "temp'rule" }
        $r = @(Get-SqlFirewallCleanupCommands @odd -ExpectedPublicAccess "Dis'abled" `
            -ObservedRuleNames @("temp'rule") -ObservedPublicAccess 'Enabled')
        $r[0] | Should -Be "Remove-AzSqlServerFirewallRule -ResourceGroupName 'rg''example' -ServerName 'sql''example' -FirewallRuleName 'temp''rule' -Force"
        $r[1] | Should -Be "Set-AzSqlServer -ResourceGroupName 'rg''example' -ServerName 'sql''example' -PublicNetworkAccess 'Dis''abled'"
    }

    It 'returns both commands when the read failed' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Disabled' -ReadFailed)
        $r.Count | Should -Be 2
        $r[0] | Should -BeLike "Remove-AzSqlServerFirewallRule *-FirewallRuleName 'temp-1234abcd' -Force"
        $r[1] | Should -BeLike "Set-AzSqlServer *-PublicNetworkAccess 'Disabled'"
    }

    It 'returns only the remove command when the read failed and access was Enabled' {
        $r = @(Get-SqlFirewallCleanupCommands @base -ExpectedPublicAccess 'Enabled' -ReadFailed)
        $r.Count | Should -Be 1
        $r[0] | Should -BeLike 'Remove-AzSqlServerFirewallRule *'
    }
}
