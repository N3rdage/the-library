# The address lookup shared by the operator scripts that open the Azure SQL firewall to
# this machine: deploy.ps1, dump-prod-to-json.ps1, refresh-local-db.ps1 and
# grant-ci-db-owner.ps1. infra/tests/PublicIpv4.Tests.ps1 exercises it.
#
# The machine's public address comes from an outside service, and the firewall is opened to
# whatever it says. Only one public IPv4 address is accepted, by the same rule the deploy
# workflow applies to the runner's address.

function Test-PublicIpv4Address {
    # Returns the address in normalised dotted form (no leading zeros) when it is a single
    # public IPv4 address, otherwise $null. No network calls.
    param([string] $Address)
    if ([string]::IsNullOrWhiteSpace($Address)) { return $null }
    $text = $Address.Trim()
    $m = [regex]::Match($text, '\A([0-9]{1,3})\.([0-9]{1,3})\.([0-9]{1,3})\.([0-9]{1,3})\z')
    if (-not $m.Success) { return $null }

    $o = @(1..4 | ForEach-Object { [int]::Parse($m.Groups[$_].Value, [System.Globalization.CultureInfo]::InvariantCulture) })
    foreach ($octet in $o) {
        if ($octet -gt 255) { return $null }
    }
    $first = $o[0]
    $second = $o[1]
    if ($first -eq 0 -or $first -eq 10 -or $first -eq 127 -or $first -ge 224) { return $null }
    if ($first -eq 100 -and $second -ge 64 -and $second -le 127) { return $null }
    if ($first -eq 169 -and $second -eq 254) { return $null }
    if ($first -eq 172 -and $second -ge 16 -and $second -le 31) { return $null }
    if ($first -eq 192 -and $second -eq 168) { return $null }

    '{0}.{1}.{2}.{3}' -f $o[0], $o[1], $o[2], $o[3]
}

function Get-PublicIpv4Address {
    # Asks api.ipify.org for this machine's public address and returns it normalised.
    # Throws when the answer is not a single public IPv4 address.
    $raw = Invoke-RestMethod -Uri 'https://api.ipify.org' -TimeoutSec 10
    $address = Test-PublicIpv4Address -Address ([string] $raw)
    if (-not $address) {
        throw 'The address lookup did not return a single public IPv4 address.'
    }
    $address
}

Export-ModuleMember -Function Test-PublicIpv4Address, Get-PublicIpv4Address
