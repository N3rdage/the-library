# Pester 5 tests for infra/SqlFirewallCleanup.psm1, the check the operator scripts make
# after removing their temporary SQL firewall rule: the pure command builder, and the
# check itself with the Az calls mocked. Run from the repo root:
#   Invoke-Pester .\infra\tests\SqlFirewallCleanup.Tests.ps1

BeforeAll {
    # Stand-ins for the Az cmdlets, which are not needed to run these tests; the module's
    # calls to them are mocked below.
    function global:Get-AzSqlServerFirewallRule { [CmdletBinding()] param([string] $ResourceGroupName, [string] $ServerName) }
    function global:Get-AzSqlServer { [CmdletBinding()] param([string] $ResourceGroupName, [string] $ServerName) }
    Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'SqlFirewallCleanup.psm1') -Force
}

AfterAll {
    foreach ($name in 'Get-AzSqlServerFirewallRule', 'Get-AzSqlServer', 'Invoke-ConfirmCleanup') {
        Remove-Item -Path "function:global:$name" -ErrorAction SilentlyContinue
    }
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

Describe 'Confirm-SqlFirewallCleanup' {
    BeforeAll {
        function global:Invoke-ConfirmCleanup([hashtable] $Call) {
            # Runs the check with its error stream captured, and splits what comes back into
            # the returned value and the error text.
            $out = @(Confirm-SqlFirewallCleanup @Call 2>&1)
            [pscustomobject]@{
                Result = @($out | Where-Object { $_ -is [bool] })
                Errors = (@($out | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] }) |
                    ForEach-Object { $_.ToString() }) -join "`n"
            }
        }
    }

    BeforeEach {
        $call = @{
            ResourceGroupName    = 'rg-example'
            ServerName           = 'sql-example'
            RuleName             = 'temp-1234abcd'
            ExpectedPublicAccess = 'Disabled'
        }
    }

    It 'returns $true and writes no error when the rule is gone and access is as it was' {
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServerFirewallRule { [pscustomobject]@{ FirewallRuleName = 'other-rule' } }
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServer { [pscustomobject]@{ PublicNetworkAccess = 'Disabled' } }
        $r = Invoke-ConfirmCleanup $call
        $r.Result.Count | Should -Be 1
        $r.Result[0] | Should -BeTrue
        $r.Errors | Should -BeNullOrEmpty
    }

    It 'returns $true when the server has no firewall rules left at all' {
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServerFirewallRule { }
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServer { [pscustomobject]@{ PublicNetworkAccess = 'Disabled' } }
        $r = Invoke-ConfirmCleanup $call
        $r.Result.Count | Should -Be 1
        $r.Result[0] | Should -BeTrue
        $r.Errors | Should -BeNullOrEmpty
    }

    It 'returns $false and names the remove command when the rule is left' {
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServerFirewallRule {
            [pscustomobject]@{ FirewallRuleName = 'other-rule' }
            [pscustomobject]@{ FirewallRuleName = 'temp-1234abcd' }
        }
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServer { [pscustomobject]@{ PublicNetworkAccess = 'Disabled' } }
        $r = Invoke-ConfirmCleanup $call
        $r.Result.Count | Should -Be 1
        $r.Result[0] | Should -BeFalse
        $r.Errors | Should -BeLike '*did not finish*'
        $r.Errors | Should -BeLike "*Remove-AzSqlServerFirewallRule -ResourceGroupName 'rg-example' -ServerName 'sql-example' -FirewallRuleName 'temp-1234abcd' -Force*"
        $r.Errors | Should -Not -BeLike '*Set-AzSqlServer *'
    }

    It 'returns $false and names both commands when reading the state back fails' {
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServerFirewallRule { throw 'signed out' }
        Mock -ModuleName SqlFirewallCleanup Get-AzSqlServer { [pscustomobject]@{ PublicNetworkAccess = 'Disabled' } }
        $r = Invoke-ConfirmCleanup $call
        $r.Result.Count | Should -Be 1
        $r.Result[0] | Should -BeFalse
        $r.Errors | Should -BeLike '*Could not confirm*'
        $r.Errors | Should -BeLike '*Remove-AzSqlServerFirewallRule *'
        $r.Errors | Should -BeLike "*Set-AzSqlServer *-PublicNetworkAccess 'Disabled'*"
    }
}
