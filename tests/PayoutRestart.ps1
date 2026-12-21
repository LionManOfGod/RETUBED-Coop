[CmdletBinding()]
param([guid]$ResumeFixture)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$old = $env:RETUBED_COOP_TRIAL_PAYOUT
try {
    if (!$ResumeFixture) {
        $ResumeFixture = [guid]::NewGuid()
        Write-Host "Interrupted payout profile $ResumeFixture"
        $env:RETUBED_COOP_TRIAL_PAYOUT = 'write'
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $ResumeFixture
    }
    $slot = "$project/build/lab/PairHost/profiles/$ResumeFixture/coop/slot-1"
    foreach ($file in @('work-order.pending','trial-assignment.txt','WorkOrders.json.gz')) {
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
    if (Test-Path -LiteralPath "$project/build/lab/PairHost/profiles/$fresh/coop/slot-1/work-order.pending") {
        throw 'Recovery left a pending payout.'
    }
    Write-Host 'PASS generated work order payout across process restart.'
} finally {
    $env:RETUBED_COOP_TRIAL_PAYOUT = $old
}
