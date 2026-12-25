[CmdletBinding()]
param(
    [switch]$Moving,
    [switch]$ResetScore,
    [switch]$Handback,
    # Supply host and guest log names in that order for a read-only replay.
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$ReplayLogs) {
    . "$PSScriptRoot/SoloGuard.ps1"
    $install = if ($env:RETUBED_ROOT) { (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path }
        else { Split-Path -Parent (Split-Path -Parent $project) }
    $roots = @(Get-SoloRoots -InstallRoot $install)
    $session = [guid]::NewGuid()
    $settings = @{
        RETUBED_COOP_TRIAL_SANDBOX = '1'
        RETUBED_COOP_RANGE = 'small'
        RETUBED_COOP_TRIAL_SCORE_RESET = [int]$ResetScore.IsPresent
        RETUBED_COOP_TRIAL_HANDBACK = [int]$Handback.IsPresent
        RETUBED_COOP_TRIAL_MOVING_RANGE = [int]$Moving.IsPresent
    }
    $prior = @{}
    $plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
    try {
        foreach ($entry in Get-ChildItem Env:) {
            if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
                $entry.Name -in 'RETUBED_COOP_PURCHASE_LAB','RETUBED_COOP_TRADE_INTERRUPT') {
                $prior[$entry.Name] = $entry.Value
                [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
            }
        }
        foreach ($key in $settings.Keys) {
            if (!$prior.ContainsKey($key)) { $prior[$key] = [Environment]::GetEnvironmentVariable($key) }
            [Environment]::SetEnvironmentVariable($key,$settings[$key])
        }
        Invoke-SoloGuard -Roots $roots -Action {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session
        }
    } finally {
        $plugin.Dispose()
        foreach ($key in $prior.Keys) {
            if ($null -eq $prior[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
        }
    }
}

foreach ($role in 'Host','Guest') {
    $folder = "$project/build/lab/Pair$role/logs"
    $guest = $role -eq 'Guest'
    if ($ReplayLogs) {
        $log = Get-Item -LiteralPath (Join-Path $folder $ReplayLogs[[int]$guest])
    } else {
        $log = Get-ChildItem -LiteralPath $folder -Filter 'player_*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    $lines = Get-Content -LiteralPath $log.FullName
    $errors = @($lines -match '^(?:\[(?:Error|Fatal)\s*:[^\]]+\]\s*)?[\w.]*Exception:')
    if ($errors.Count) { throw "$role logged $($errors[0])" }
    $profile = @($lines -match '^\[Recomp\] user data folder ')
    if ($profile.Count -ne 1 -or $profile[0] -notmatch "[\\/]Pair$role[\\/]profiles[\\/]([a-f0-9-]{36})$") {
        throw "Missing $role trial profile."
    }
    if ($ReplayLogs -and !$guest) { $session = [guid]$Matches[1] }
    if ([guid]$Matches[1] -ne $session) { throw "Wrong $role trial profile." }

    # Require each event in sequence, including both teleports to the same bay.
    $markers = 'PASS |Loaded |Range devices=|Practical courses=|Native bullseye |Observed target |' +
        'Guest firing |Guest owns pistol |Followed host bay=|Return requested via '
    $events = @(($lines -cmatch "^(\[Sandbox\] ($markers)|\[Info\s+:Multiplayer by LionManOfGod\] PASS sandbox return)") -creplace '^\[Sandbox\] ','')
    $expected = @()
    if (!$guest) { $expected += 'PASS host station button 15' }
    $expected += 'Loaded extref://footlong\.base/SceneDef_ChallengesRange catalog=(?<catalog>\d+)', 'Range devices=0'
    foreach ($arrival in 1,2) {
        if ($guest) { $expected += "Followed host bay=$bay slot=1 at=.+" }
        $expected += 'PASS bay arrival bay=(?<arrival>[1-9]\d*) offset=\d+[.,]\d+'
    }
    $expected += 'PASS same bay restart','Practical courses=0'
    if ($guest) {
        $expected += 'Observed target at (?<origin>\(.+\))','Guest firing from \(.+\) at (?<aim>\(.+\))'
    } else {
        $expected += 'Native bullseye at \(.+\) radius=.+'
    }
    if ($Moving) {
        $action = if ($guest) { 'guest fire' } else { 'host completion' }
        $expected += "PASS moving bullseye $action deltaMm=(?<mm>\d+) intervalMs=(?<ms>\d+) ageMs=(?<age>\d+)"
    }
    $expected += 'PASS shared bullseye hit points=100','PASS running challenge clock and points'
    if ($ResetScore) {
        $expected += 'PASS score reset 37 idle=0 running=0 next=11 revisions=(?<priorRev>[1-9]\d*)/(?<idleRev>[1-9]\d*)/(?<nextRev>[1-9]\d*)'
    }
    $expected += 'PASS failure, dismissal, standard and practical scores'
    if ($guest) { $expected += 'Followed host bay=0 slot=1 at=.+' }
    $expected += 'PASS lobby return bay=0 offset=\d+[.,]\d+','Guest owns pistol (?<owned>[1-9]\d*)',
        'PASS guest lifted equipped pistol (?<lifted>[1-9]\d*)'
    if ($Handback) {
        $expected += 'PASS handback release id=(?<owned>[1-9]\d*) guest=(?<buyer>[1-9]\d*) epoch=(?<held>[1-9]\d*)/(?<released>[1-9]\d*)',
            'PASS handback right id=(?<owned>[1-9]\d*) host=(?<receiver>[1-9]\d*) epoch=(?<released>[1-9]\d*) shots=0',
            'PASS handback loose id=(?<owned>[1-9]\d*) epoch=(?<loose>[1-9]\d*) rounds=3 shots=0'
    }
    if ($guest) { $expected += 'Return requested via wrist menu' }
    $expected += '\[Info\s+:Multiplayer by LionManOfGod\] PASS sandbox return with unchanged account'
    if ($events.Count -ne $expected.Count) { throw "Missing or repeated $role small range events in $($log.Name)." }
    $values = @{}
    for ($i = 0; $i -lt $expected.Count; $i++) {
        if ($events[$i] -cnotmatch "^$($expected[$i])$") { throw "Unexpected $role small range event $($events[$i])" }
        foreach ($key in 'arrival','catalog','owned','lifted','origin','aim','mm','ms','age','priorRev','idleRev','nextRev','buyer','receiver','held','released','loose') {
            if (!$Matches.ContainsKey($key)) { continue }
            if ($values.ContainsKey($key) -and $values[$key] -cne $Matches[$key]) { throw "$role changed small range $key." }
            $values[$key] = $Matches[$key]
        }
    }
    if ($Moving) {
        if ([int]$values.mm -lt 3 -or [int]$values.ms -lt 30 -or [int]$values.ms -gt 150 -or [int]$values.age -gt 150) {
            throw "Insufficient recent bullseye motion at $action."
        }
        Write-Host "$action motion $($values.mm) mm in $($values.ms) ms, sample age $($values.age) ms"
    }
    if ($ResetScore) {
        if ([uint32]$values.idleRev -ne [uint32]$values.priorRev + 1 -or
            [uint32]$values.nextRev -ne [uint32]$values.idleRev + 1 -or
            ($guest -and $baseline.priorRev -cne $values.priorRev)) {
            throw "Wrong $role score reset revisions."
        }
        Write-Host "$role score reset revisions $($values.priorRev)/$($values.idleRev)/$($values.nextRev)"
    }
    if ($Handback) {
        if ([uint64]$values.buyer -eq [uint64]$values.receiver -or
            [uint32]$values.released -ne [uint32]$values.held + 1 -or
            [uint32]$values.loose -ne [uint32]$values.released + 1 -or
            ($guest -and ($values.receiver -ne $baseline.receiver -or $values.buyer -ne $baseline.buyer -or
                $values.held -ne $baseline.held))) {
            throw "Invalid $role handback owners or epochs."
        }
        Write-Host "$role handback pistol=$($values.owned) epochs=$($values.held)/$($values.released)/$($values.loose)"
    }
    if ($values.owned -ne $values.lifted) { throw "$role lifted a different pistol." }
    if (!$guest) {
        $bay = $values.arrival
        $baseline = $values
    } else {
        foreach ($key in 'arrival','catalog','owned') {
            if ($baseline[$key] -ne $values[$key]) { throw "Small range peers disagree about $key." }
        }
        if ($values.origin -eq $values.aim) { throw 'Guest fired at the original stationary target position.' }
    }
}
Write-Host "PASS small range $session bay=$bay restart, shot during motion=$($Moving.IsPresent), scores, pistol=$($baseline.owned) and unchanged accounts"
