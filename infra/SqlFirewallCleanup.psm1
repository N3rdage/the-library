<#
.SYNOPSIS
    Checks, after an operator script's clean-up, that the Azure SQL server is back as it was.

.DESCRIPTION
    Used by the operator scripts that open the SQL firewall to this machine and turn public
    network access on when it was off: deploy.ps1, dump-prod-to-json.ps1,
    refresh-local-db.ps1, grant-ci-db-owner.ps1 and import-set.ps1. Their clean-up runs
    with errors silenced, so this reads the state back: the server's firewall rules and its
    PublicNetworkAccess. When the temporary rule is still there, or public access is not
    what it was before the script started, it writes an error that holds the exact
    commands to run by hand, and the caller exits non-zero.

    For local, interactive runs only. The error text names the resource group and server,
    so a script that a workflow runs must not call this: the names would land in a public
    log. infra/tests/SqlFirewallCleanup.Tests.ps1 exercises both functions, with the Az
    calls mocked.
#>

function ConvertTo-SingleQuotedLiteral {
    # A PowerShell single-quoted string literal for the value, with embedded quotes doubled.
    param([string] $Value)
    "'" + $Value.Replace("'", "''") + "'"
}

function Get-SqlFirewallCleanupCommands {
    # Pure: no Azure calls. Writes the commands to run by hand to the pipeline, one string
    # each (nothing when the observed state is clean); callers wrap the call in @(...). When -ReadFailed is set the observed values are ignored and
    # the commands for everything the script may have changed are returned.
    param(
        [Parameter(Mandatory)] [string] $ResourceGroupName,
        [Parameter(Mandatory)] [string] $ServerName,
        [Parameter(Mandatory)] [string] $RuleName,
        # PublicNetworkAccess as read before the script changed anything.
        [string] $ExpectedPublicAccess,
        [string[]] $ObservedRuleNames = @(),
        [string] $ObservedPublicAccess,
        [switch] $ReadFailed
    )

    $rg = ConvertTo-SingleQuotedLiteral $ResourceGroupName
    $server = ConvertTo-SingleQuotedLiteral $ServerName
    $commands = @()

    $ruleLeft = $ReadFailed -or (@($ObservedRuleNames) -contains $RuleName)
    if ($ruleLeft) {
        $rule = ConvertTo-SingleQuotedLiteral $RuleName
        $commands += "Remove-AzSqlServerFirewallRule -ResourceGroupName $rg -ServerName $server -FirewallRuleName $rule -Force"
    }

    # The scripts only change public access when it was not Enabled, so only then is there
    # anything to put back; a blank expected value means it could not be read at the start.
    if (-not [string]::IsNullOrWhiteSpace($ExpectedPublicAccess)) {
        $accessLeft = if ($ReadFailed) {
            $ExpectedPublicAccess -ne 'Enabled'
        } else {
            $ObservedPublicAccess -ne $ExpectedPublicAccess
        }
        if ($accessLeft) {
            $previous = ConvertTo-SingleQuotedLiteral $ExpectedPublicAccess
            $commands += "Set-AzSqlServer -ResourceGroupName $rg -ServerName $server -PublicNetworkAccess $previous"
        }
    }

    $commands
}

function Confirm-SqlFirewallCleanup {
    # Reads the server's firewall rules and public access back and returns $true when the
    # temporary rule is gone and public access is as it was. Otherwise (or when the read
    # fails) writes an error with the commands to run by hand and returns $false; the
    # caller turns that into a non-zero exit.
    param(
        [Parameter(Mandatory)] [string] $ResourceGroupName,
        [Parameter(Mandatory)] [string] $ServerName,
        [Parameter(Mandatory)] [string] $RuleName,
        [string] $ExpectedPublicAccess
    )

    $common = @{
        ResourceGroupName    = $ResourceGroupName
        ServerName           = $ServerName
        RuleName             = $RuleName
        ExpectedPublicAccess = $ExpectedPublicAccess
    }

    $readFailed = $false
    try {
        $rules = @(Get-AzSqlServerFirewallRule -ResourceGroupName $ResourceGroupName -ServerName $ServerName -ErrorAction Stop |
            ForEach-Object { $_.FirewallRuleName })
        $access = [string] (Get-AzSqlServer -ResourceGroupName $ResourceGroupName -ServerName $ServerName -ErrorAction Stop).PublicNetworkAccess
    }
    catch {
        $readFailed = $true
    }

    $commands = if ($readFailed) {
        @(Get-SqlFirewallCleanupCommands @common -ReadFailed)
    } else {
        @(Get-SqlFirewallCleanupCommands @common -ObservedRuleNames $rules -ObservedPublicAccess $access)
    }

    if ($commands.Count -eq 0) {
        Write-Host 'Checked: the temporary firewall rule is gone and public network access is as it was.'
        return $true
    }

    $what = if ($readFailed) {
        'Could not confirm the clean-up of the SQL firewall (reading its state back failed). Sign in again if needed and check it; if the clean-up did not happen, run these commands by hand:'
    } else {
        'The SQL firewall clean-up did not finish: the server may still be open to this machine or publicly reachable. Run these commands by hand:'
    }
    $message = "$what`n" + (($commands | ForEach-Object { "  $_" }) -join "`n")
    Write-Error $message -ErrorAction Continue
    return $false
}

Export-ModuleMember -Function Get-SqlFirewallCleanupCommands, Confirm-SqlFirewallCleanup
