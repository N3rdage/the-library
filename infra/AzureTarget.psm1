# The Azure sign-in shared by the operator scripts under infra/ (deploy.ps1,
# dump-prod-to-json.ps1, refresh-local-db.ps1, import-set.ps1,
# rotate-easy-auth-secret.ps1, setup-github-oidc.ps1 and
# setup-bookshelf-apk-identity.ps1). infra/tests/AzureTarget.Tests.ps1 exercises it.
#
# -TenantId and -SubscriptionId are optional on those scripts. When they are omitted the
# account already signed in decides: the Az context first, then `az account show`, then an
# interactive Connect-AzAccount. A subscription that was resolved this way (not given) is
# shown by name before anything runs, and the scripts that change Azure ask first.
# A subscription is never searched for or guessed: the resource the script needs must be in
# the one resolved, or the script stops and says so.

function Get-AzCliAccount {
    # The tenant and subscription of the Azure CLI's signed-in account, or $null when `az` is
    # not on PATH or nobody is signed in to it.
    if (-not (Get-Command az -ErrorAction SilentlyContinue)) { return $null }
    try {
        $json = & az account show --output json 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $json) { return $null }
        $a = ($json -join "`n") | ConvertFrom-Json
        if (-not $a.id -or -not $a.tenantId) { return $null }
        [pscustomobject]@{ TenantId = [string] $a.tenantId; SubscriptionId = [string] $a.id }
    }
    catch { $null }
}

function Test-AzContextMatches {
    # True when the context has a subscription and agrees with whichever ids were given.
    param($Context, [string] $TenantId, [string] $SubscriptionId)
    if (-not $Context -or -not $Context.Subscription) { return $false }
    if ($SubscriptionId -and $Context.Subscription.Id -ne $SubscriptionId) { return $false }
    if ($TenantId -and $Context.Tenant.Id -ne $TenantId) { return $false }
    $true
}

function New-AzureTarget {
    param($Context, [bool] $Resolved)
    if (-not $Context -or -not $Context.Subscription -or -not $Context.Subscription.Id) {
        throw 'No Azure subscription is selected after signing in. Pass -SubscriptionId to choose one.'
    }
    [pscustomobject]@{
        TenantId         = [string] $Context.Tenant.Id
        SubscriptionId   = [string] $Context.Subscription.Id
        SubscriptionName = [string] $Context.Subscription.Name
        Account          = [string] $Context.Account.Id
        Resolved         = $Resolved
    }
}

function Resolve-AzureTarget {
    # Signs in (or reuses the signed-in account) and returns the tenant and subscription the
    # script will work in. Resolved is $true when -SubscriptionId was not given.
    [CmdletBinding()]
    param([string] $TenantId, [string] $SubscriptionId)

    if ($TenantId -and $SubscriptionId) {
        Connect-AzAccount -Tenant $TenantId -Subscription $SubscriptionId | Out-Null
        Set-AzContext -Tenant $TenantId -Subscription $SubscriptionId | Out-Null
        return New-AzureTarget -Context (Get-AzContext) -Resolved $false
    }

    $resolved = -not $SubscriptionId
    $context = Get-AzContext -ErrorAction SilentlyContinue
    if (Test-AzContextMatches -Context $context -TenantId $TenantId -SubscriptionId $SubscriptionId) {
        return New-AzureTarget -Context $context -Resolved $resolved
    }

    # A context on another subscription, and a subscription was asked for: switch to it.
    if ($context -and $SubscriptionId) {
        try {
            $switch = @{ Subscription = $SubscriptionId }
            if ($TenantId) { $switch.Tenant = $TenantId }
            $switched = Set-AzContext @switch -ErrorAction Stop
            if (-not $switched) { $switched = Get-AzContext }
            if (Test-AzContextMatches -Context $switched -TenantId $TenantId -SubscriptionId $SubscriptionId) {
                return New-AzureTarget -Context $switched -Resolved $resolved
            }
        }
        catch { }
    }

    # No usable Az context: ask the Azure CLI, else let Connect-AzAccount prompt.
    $tenant = $TenantId
    $subscription = $SubscriptionId
    $cli = Get-AzCliAccount
    if ($cli) {
        # The CLI's account counts only when it agrees with whichever ids were given.
        $cliMatches = (-not $subscription -or $subscription -eq $cli.SubscriptionId) -and
                      (-not $tenant -or $tenant -eq $cli.TenantId)
        if ($cliMatches) {
            if (-not $tenant) { $tenant = $cli.TenantId }
            if (-not $subscription) { $subscription = $cli.SubscriptionId }
        }
    }
    $connect = @{}
    if ($tenant) { $connect.Tenant = $tenant }
    if ($subscription) { $connect.Subscription = $subscription }
    Connect-AzAccount @connect | Out-Null

    $context = Get-AzContext
    if ($SubscriptionId -and $context -and $context.Subscription.Id -ne $SubscriptionId) {
        $switch = @{ Subscription = $SubscriptionId }
        if ($TenantId) { $switch.Tenant = $TenantId }
        $switched = Set-AzContext @switch
        if ($switched) { $context = $switched } else { $context = Get-AzContext }
    }
    New-AzureTarget -Context $context -Resolved $resolved
}

function Write-AzureTarget {
    # Names the subscription and the account, so a wrong subscription is seen at once.
    param([Parameter(Mandatory)] $Target)
    Write-Host "Azure subscription: $($Target.SubscriptionName)"
    $note = if ($Target.Resolved) { " (the signed-in account's subscription; pass -SubscriptionId to use another)" } else { '' }
    Write-Host "Signed in as:       $($Target.Account)$note"
}

function Assert-ResourceGroupInTarget {
    # Stops when the resource group is not in the resolved subscription. With
    # -CreatedByScript (deploy.ps1, which makes the group on a first run) it checks only a
    # resolved subscription, and says a first run in a new subscription must name it.
    param(
        [Parameter(Mandatory)] $Target,
        [Parameter(Mandatory)] [string] $ResourceGroupName,
        [switch] $CreatedByScript
    )
    if ($CreatedByScript -and -not $Target.Resolved) { return }
    $rg = Get-AzResourceGroup -Name $ResourceGroupName -ErrorAction SilentlyContinue
    if ($rg) { return }
    if ($CreatedByScript) {
        throw "Resource group '$ResourceGroupName' is not in subscription '$($Target.SubscriptionName)', the signed-in account's subscription. A first run in a new subscription should pass -SubscriptionId (and -TenantId) explicitly."
    }
    throw "Resource group '$ResourceGroupName' is not in subscription '$($Target.SubscriptionName)'. Pass -SubscriptionId to use a different subscription."
}

function Confirm-AzureTarget {
    # For scripts that change Azure: when the subscription was resolved rather than given,
    # asks (y/N) with the subscription named. Returns $true to go on.
    param([Parameter(Mandatory)] $Target, [string] $Action = 'Continue')
    if (-not $Target.Resolved) { return $true }
    $answer = Read-Host "$Action in subscription '$($Target.SubscriptionName)'? (y/N)"
    $answer -match '^\s*y(es)?\s*$'
}

Export-ModuleMember -Function Resolve-AzureTarget, Write-AzureTarget, Assert-ResourceGroupInTarget, Confirm-AzureTarget, Get-AzCliAccount
