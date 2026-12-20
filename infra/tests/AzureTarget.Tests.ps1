# Pester 5 tests for infra/AzureTarget.psm1, the sign-in shared by the operator scripts.
# Run from the repo root:
#   Invoke-Pester .\infra\tests\AzureTarget.Tests.ps1

BeforeAll {
    # Stand-ins for the Az cmdlets, which are not needed to run these tests; the module's
    # calls to them are mocked below.
    function global:Get-AzContext { [CmdletBinding()] param() }
    function global:Connect-AzAccount { [CmdletBinding()] param([string] $Tenant, [string] $Subscription) }
    function global:Set-AzContext { [CmdletBinding()] param([string] $Tenant, [string] $Subscription) }
    function global:Get-AzResourceGroup { [CmdletBinding()] param([string] $Name) }
    Import-Module (Join-Path (Split-Path $PSScriptRoot -Parent) 'AzureTarget.psm1') -Force

    $global:Tenant1 = '00000000-0000-0000-0000-000000000001'
    $global:Sub1 = '00000000-0000-0000-0000-000000000002'
    $global:Tenant2 = '00000000-0000-0000-0000-000000000003'
    $global:Sub2 = '00000000-0000-0000-0000-000000000004'

    function global:New-Context($Tenant, $Sub, $Name = 'Test Sub', $Account = 'someone@example.test') {
        [pscustomobject]@{
            Tenant       = [pscustomobject]@{ Id = $Tenant }
            Subscription = [pscustomobject]@{ Id = $Sub; Name = $Name }
            Account      = [pscustomobject]@{ Id = $Account }
        }
    }
}

AfterAll {
    foreach ($name in 'Get-AzContext', 'Connect-AzAccount', 'Set-AzContext', 'Get-AzResourceGroup') {
        Remove-Item -Path "function:global:$name" -ErrorAction SilentlyContinue
    }
}

Describe 'Resolve-AzureTarget' {
    BeforeEach {
        Mock -ModuleName AzureTarget Connect-AzAccount { }
        Mock -ModuleName AzureTarget Set-AzContext { }
        Mock -ModuleName AzureTarget Get-AzCliAccount { $null }
    }

    It 'connects with both ids when both are given, and is not Resolved' {
        Mock -ModuleName AzureTarget Get-AzContext { New-Context $global:Tenant1 $global:Sub1 }
        $t = Resolve-AzureTarget -TenantId $global:Tenant1 -SubscriptionId $global:Sub1
        $t.Resolved | Should -BeFalse
        $t.SubscriptionId | Should -Be $global:Sub1
        Should -Invoke -ModuleName AzureTarget Connect-AzAccount -Times 1 -Exactly -ParameterFilter { $Tenant -eq $global:Tenant1 -and $Subscription -eq $global:Sub1 }
        Should -Invoke -ModuleName AzureTarget Set-AzContext -Times 1 -Exactly -ParameterFilter { $Tenant -eq $global:Tenant1 -and $Subscription -eq $global:Sub1 }
    }

    It 'uses the existing context when neither id is given' {
        Mock -ModuleName AzureTarget Get-AzContext { New-Context $global:Tenant1 $global:Sub1 'My Sub' 'me@example.test' }
        $t = Resolve-AzureTarget
        $t.Resolved | Should -BeTrue
        $t.TenantId | Should -Be $global:Tenant1
        $t.SubscriptionId | Should -Be $global:Sub1
        $t.SubscriptionName | Should -Be 'My Sub'
        $t.Account | Should -Be 'me@example.test'
        Should -Invoke -ModuleName AzureTarget Connect-AzAccount -Times 0 -Exactly
    }

    It 'connects with the ids of the Azure CLI account when there is no Az context' {
        $global:signedIn = $false
        Mock -ModuleName AzureTarget Get-AzContext { if ($global:signedIn) { New-Context $global:Tenant2 $global:Sub2 } }
        Mock -ModuleName AzureTarget Connect-AzAccount { $global:signedIn = $true }
        Mock -ModuleName AzureTarget Get-AzCliAccount { [pscustomobject]@{ TenantId = $global:Tenant2; SubscriptionId = $global:Sub2 } }
        $t = Resolve-AzureTarget
        $t.Resolved | Should -BeTrue
        $t.SubscriptionId | Should -Be $global:Sub2
        Should -Invoke -ModuleName AzureTarget Connect-AzAccount -Times 1 -Exactly -ParameterFilter { $Tenant -eq $global:Tenant2 -and $Subscription -eq $global:Sub2 }
    }

    It 'ignores the Azure CLI account when it is in another tenant than the one given' {
        $global:signedIn = $false
        Mock -ModuleName AzureTarget Get-AzContext { if ($global:signedIn) { New-Context $global:Tenant1 $global:Sub1 } }
        Mock -ModuleName AzureTarget Connect-AzAccount { $global:signedIn = $true }
        Mock -ModuleName AzureTarget Get-AzCliAccount { [pscustomobject]@{ TenantId = $global:Tenant2; SubscriptionId = $global:Sub2 } }
        $t = Resolve-AzureTarget -TenantId $global:Tenant1
        $t.SubscriptionId | Should -Be $global:Sub1
        Should -Invoke -ModuleName AzureTarget Connect-AzAccount -Times 1 -Exactly -ParameterFilter { $Tenant -eq $global:Tenant1 -and -not $Subscription }
    }

    It 'signs in interactively with no ids when nothing is signed in anywhere' {
        $global:signedIn = $false
        Mock -ModuleName AzureTarget Get-AzContext { if ($global:signedIn) { New-Context $global:Tenant1 $global:Sub1 } }
        Mock -ModuleName AzureTarget Connect-AzAccount { $global:signedIn = $true }
        $t = Resolve-AzureTarget
        $t.SubscriptionId | Should -Be $global:Sub1
        Should -Invoke -ModuleName AzureTarget Connect-AzAccount -Times 1 -Exactly -ParameterFilter { -not $Tenant -and -not $Subscription }
    }

    It 'switches the context to a given subscription without signing in again' {
        Mock -ModuleName AzureTarget Get-AzContext { New-Context $global:Tenant1 $global:Sub1 }
        Mock -ModuleName AzureTarget Set-AzContext { New-Context $global:Tenant1 $global:Sub2 'Other Sub' }
        $t = Resolve-AzureTarget -SubscriptionId $global:Sub2
        $t.Resolved | Should -BeFalse
        $t.SubscriptionId | Should -Be $global:Sub2
        $t.SubscriptionName | Should -Be 'Other Sub'
        Should -Invoke -ModuleName AzureTarget Set-AzContext -Times 1 -Exactly -ParameterFilter { $Subscription -eq $global:Sub2 }
        Should -Invoke -ModuleName AzureTarget Connect-AzAccount -Times 0 -Exactly
    }

    It 'throws when no subscription is selected after signing in' {
        Mock -ModuleName AzureTarget Get-AzContext { $null }
        { Resolve-AzureTarget } | Should -Throw '*No Azure subscription*'
    }
}

Describe 'Assert-ResourceGroupInTarget' {
    BeforeAll {
        $script:target = [pscustomobject]@{ SubscriptionName = 'My Sub'; Resolved = $true }
    }

    It 'passes when the resource group exists' {
        Mock -ModuleName AzureTarget Get-AzResourceGroup { [pscustomobject]@{ ResourceGroupName = 'rg-x' } }
        { Assert-ResourceGroupInTarget -Target $target -ResourceGroupName 'rg-x' } | Should -Not -Throw
    }

    It 'throws naming the subscription when the resource group is missing' {
        Mock -ModuleName AzureTarget Get-AzResourceGroup { $null }
        { Assert-ResourceGroupInTarget -Target $target -ResourceGroupName 'rg-x' } | Should -Throw "*'rg-x' is not in subscription 'My Sub'*-SubscriptionId*"
    }

    It 'skips the check for a script that creates the group when the subscription was given' {
        Mock -ModuleName AzureTarget Get-AzResourceGroup { $null }
        $given = [pscustomobject]@{ SubscriptionName = 'My Sub'; Resolved = $false }
        { Assert-ResourceGroupInTarget -Target $given -ResourceGroupName 'rg-x' -CreatedByScript } | Should -Not -Throw
    }

    It 'asks for an explicit subscription on a first run when the group is missing' {
        Mock -ModuleName AzureTarget Get-AzResourceGroup { $null }
        { Assert-ResourceGroupInTarget -Target $target -ResourceGroupName 'rg-x' -CreatedByScript } | Should -Throw '*first run*-SubscriptionId*'
    }
}

Describe 'Confirm-AzureTarget' {
    It 'does not ask when the subscription was given' {
        Mock -ModuleName AzureTarget Read-Host { 'n' }
        Confirm-AzureTarget -Target ([pscustomobject]@{ SubscriptionName = 'S'; Resolved = $false }) | Should -BeTrue
        Should -Invoke -ModuleName AzureTarget Read-Host -Times 0 -Exactly
    }

    It 'goes on only after a yes when the subscription was resolved' {
        $t = [pscustomobject]@{ SubscriptionName = 'S'; Resolved = $true }
        Mock -ModuleName AzureTarget Read-Host { 'y' }
        Confirm-AzureTarget -Target $t | Should -BeTrue
        Mock -ModuleName AzureTarget Read-Host { '' }
        Confirm-AzureTarget -Target $t | Should -BeFalse
    }
}
