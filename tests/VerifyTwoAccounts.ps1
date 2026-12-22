# Offline TA2 proof from the two authoritative accounts, independent of Hub logs.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Profile,
    [guid]$BeforeProfile
)
$ErrorActionPreference = 'Stop'

# Reuse the read-only RCC2/OWR1 decoder. It binds host/guests to the two
# player.id files and checks campaign.id and both primary hashes on restore.
$options = @{ Profile = $Profile }
if ($PSBoundParameters.ContainsKey('BeforeProfile')) { $options.BeforeProfile = $BeforeProfile }
. "$PSScriptRoot/VerifyRestartAccounts.ps1" @options 6>$null

$order = 'extref://footlong.base/wo_threatassessment2'
$tutorial = 'extref://footlong.base/wo_001_confirmdigitcount'
$snapshots = @($after)
if ($options.ContainsKey('BeforeProfile')) { $snapshots += $before }
foreach ($snapshot in $snapshots) {
    # A queued reward can still be replayed even when both primaries look paid.
    foreach ($directory in $snapshot.Folder,"$($snapshot.Folder)/host") {
        if (Get-ChildItem -LiteralPath $directory -Force -Filter 'work-order*.pending*') {
            throw 'Invalid TA2 payment evidence. A reward journal remains.'
        }
    }
    foreach ($role in 'host','guests') {
        $account = $snapshot[$role]
        # The timed tutorial may have paid before the guest joined.
        $extra = [int]$account.Receipts.Contains($tutorial)
        if (!$account.Receipts.Contains($order) -or $account.Paid -ne (1 + $extra) -or
            $account.XP -ne (100 + 25 * $extra) -or $account.Balance -ne 0 -or
            $account.Meat -ne 0 -or $account.Metal -ne 0 -or $account.Mustard -ne 0 -or
            $account.Items.Count -ne 0) {
            throw "Invalid TA2 payment evidence for $role."
        }
    }
}
Write-Host 'PASS TA2 paid 100 XP once per player, with only the optional 25 XP tutorial allowed.'
if ($options.ContainsKey('BeforeProfile')) {
    Write-Host 'PASS TA2 campaign identity and both account files unchanged after restore.'
}
