[CmdletBinding()]
param([guid]$ResumeFixture, [switch]$BlockJournal)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$old = $env:RETUBED_COOP_TRIAL_PAYOUT
$oldBlock = $env:RETUBED_COOP_TRIAL_BLOCK_JOURNAL
try {
    $env:RETUBED_COOP_TRIAL_BLOCK_JOURNAL = [int]$BlockJournal.IsPresent
    if (!$ResumeFixture) {
        $ResumeFixture = [guid]::NewGuid()
        Write-Host "Interrupted payout profile $ResumeFixture"
        $env:RETUBED_COOP_TRIAL_PAYOUT = 'write'
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $ResumeFixture
    }
    $slot = "$project/build/lab/PairHost/profiles/$ResumeFixture/coop/slot-1"
    $pending = @(Get-ChildItem -LiteralPath $slot -Filter 'work-order*.pending' -Recurse -File)
    $expected = if ($BlockJournal) { 'host' } else { 'slot-1' }
    if ($pending.Count -ne 1 -or $pending[0].Directory.Name -ne $expected) {
        throw "Expected exactly one payout journal in $expected."
    }
    foreach ($file in @('trial-assignment.txt','WorkOrders.json.gz')) {
        if (!(Test-Path -LiteralPath "$slot/$file" -PathType Leaf)) { throw "Missing $file in $slot" }
    }
    $fresh = [guid]::NewGuid()
    foreach ($role in @('Host','Guest')) {
        $profiles = "$project/build/lab/Pair$role/profiles"
        $dest = New-Item -ItemType Directory -Path "$profiles/$fresh"
        Copy-Item -LiteralPath "$profiles/$ResumeFixture/coop" -Destination $dest.FullName -Recurse
    }
    Write-Host "Recovering payout profile $fresh"
    $env:RETUBED_COOP_TRIAL_PAYOUT = 'read'
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
    if (Get-ChildItem -LiteralPath "$project/build/lab/PairHost/profiles/$fresh/coop/slot-1" -Recurse -File -Filter 'work-order*.pending') {
        throw 'Recovery left a pending payout.'
    }
    Write-Host 'PASS generated work order payout across process restart.'
} finally {
    $env:RETUBED_COOP_TRIAL_PAYOUT = $old
    $env:RETUBED_COOP_TRIAL_BLOCK_JOURNAL = $oldBlock
}
