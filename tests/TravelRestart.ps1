[CmdletBinding()]
param([switch]$ThirdFacility)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$chain = $env:RETUBED_COOP_TRIAL_CHAIN
$steps = if ($ThirdFacility) { 2 } else { 1 }
$old = $env:RETUBED_COOP_TRIAL_TRANSIT
$seed = $env:RETUBED_COOP_TRIAL_SEED
$next = $env:RETUBED_COOP_TRIAL_NEXT
$write = [guid]::NewGuid()
$read = [guid]::NewGuid()
try {
    $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
    $env:RETUBED_COOP_TRIAL_NEXT = '1'
    $env:RETUBED_COOP_TRIAL_CHAIN = [int]$ThirdFacility.IsPresent
    $env:RETUBED_COOP_TRIAL_TRANSIT = 'write'
    Write-Host "Capture profile $write"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $write
    function Get-TravelGear([string]$action) {
        $log = Get-ChildItem "$project/build/lab/PairHost/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $moves = @(Select-String -LiteralPath $log.FullName -Pattern "^\[Carry\] $action (.+ instance=-?\d+)$")
        if ($moves.Count -lt 3) { throw "Missing $action travel identities." }
        $moves | Select-Object -Last 3 | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object
    }
    function Get-TravelScore([string]$role,[string]$action) {
        $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $scores = @(Select-String -LiteralPath $log.FullName -Pattern "^\[Transit\] $action scores levels=$steps total=(-?\d+)$")
        if ($scores.Count -ne 1) { throw "Missing $action campaign score in $($log.Name)" }
        return $scores[0].Matches[0].Groups[1].Value
    }
    $scoresBefore = @{}
    $saved = @(Get-TravelGear 'Saved')
    foreach ($role in @('Host','Guest')) {
        $scoresBefore[$role] = Get-TravelScore $role 'Saved'
        $profiles = "$project/build/lab/Pair$role/profiles"
        $newProfile = New-Item -ItemType Directory -Path "$profiles/$read"
        Copy-Item -LiteralPath "$profiles/$write/coop" -Destination $newProfile.FullName -Recurse
    }
    $env:RETUBED_COOP_TRIAL_TRANSIT = 'read'
    $env:RETUBED_COOP_TRIAL_SEED = '98765'
    Write-Host "Recovery profile $read"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -ResumeCampaign -Session $read
    foreach ($role in @('Host','Guest')) {
        if ((Get-TravelScore $role 'Restored') -ne $scoresBefore[$role]) {
            throw "Changed $role campaign score after restart."
        }
        Write-Host "PASS $role recovered original campaign score $($scoresBefore[$role])"
        $root = "$project/build/lab/Pair$role/profiles/$read/coop"
        if (@(Get-ChildItem $root -Recurse -File | Where-Object { $_.Directory.Name -eq 'transit' }).Count) {
            throw 'Recovered checkpoint remained active.'
        }
    }
    $restored = @(Get-TravelGear 'Restored')
    if (Compare-Object $saved $restored) { throw 'Shared gear changed across restart.' }
    if ($ThirdFacility) {
        $hostLab = "$project/build/lab/PairHost"
        $log = Get-ChildItem "$hostLab/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        & "$PSScriptRoot/VerifyRunHistory.ps1" -Session $read -HostLog $log.FullName -Stage 2
    }
    Write-Host 'PASS inter-facility restart from isolated campaign data.'
} finally {
    $env:RETUBED_COOP_TRIAL_TRANSIT = $old
    $env:RETUBED_COOP_TRIAL_SEED = $seed
    $env:RETUBED_COOP_TRIAL_NEXT = $next
    $env:RETUBED_COOP_TRIAL_CHAIN = $chain
}
