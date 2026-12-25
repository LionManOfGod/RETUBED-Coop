[CmdletBinding()]
param(
    [switch]$Stash,
    # Replay reads the archived host and guest player logs, in that order.
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$session = [guid]::Empty
if (!$PSBoundParameters.ContainsKey('ReplayLogs')) {
    $session = [guid]::NewGuid()
    # Do not inherit a competing campaign, restart or handoff fixture.
    $settings = @{}
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) { $settings[$entry.Name] = $null }
    if ($Stash) {
        $settings.RETUBED_COOP_TRIAL_TUBE_STASH = '1'
        $settings.RETUBED_COOP_TRIAL_SEED = '-2000510018'
    } else {
        $settings.RETUBED_COOP_TRIAL_INTERNAL_MAG = '1'
        $settings.RETUBED_COOP_TRIAL_TUBE_HANDOFF = '1'
    }
    $prior = @{}
    try {
        foreach ($key in $settings.Keys) {
            $prior[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key,$settings[$key])
        }
        Write-Host "Model37 trial profile $session"
        $started = Get-Date
        if ($Stash) { & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session }
        else { & "$project/scripts/Start-Hub.ps1" -Pair -Handoff -Session $session }
    } finally {
        foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    }
} elseif (!$ReplayLogs) {
    throw 'Supply the host and guest replay filenames.'
}

$travel = '[Tube] PASS Model37 travel JSON preserved seed, spent chamber and ordered live buck / spent slug.'
$hostReturn = '[Tube] PASS host recovered the same Model37 with ordered shells and unchanged primers.'
$guestReturn = '[Tube] PASS guest observed spent Model37 chamber through lift and return.'
$buck = 'extref://footlong.base/Round_12GA_2_75_00Buck'
$slug = 'extref://footlong.base/Round_12GA_2_75_LeadRoundSlug'
$shells = [regex]::Escape("chamber=$buck/True tube=$buck/False,$slug/True")
$proof = @{}
foreach ($role in 'Host','Guest') {
    $guest = $role -eq 'Guest'
    $folder = "$project/build/lab/Pair$role/logs"
    if ($ReplayLogs) {
        $log = Get-Item -LiteralPath (Join-Path $folder $ReplayLogs[[int]$guest])
    } else {
        $log = Get-ChildItem -LiteralPath $folder -File -Filter 'player_*.log' |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (!$log -or $log.LastWriteTime -lt $started) { throw "Missing fresh $role log." }
    }
    $lines = @(Get-Content -LiteralPath $log.FullName)
    $profile = @($lines -match '^\[Recomp\] user data folder ')
    if ($profile.Count -ne 1 -or $profile[0] -notmatch "^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]Pair$role[\\/]profiles[\\/]([a-f0-9-]{36})$") {
        throw "Missing exact $role trial profile in $($log.Name)."
    }
    $id = [guid]::ParseExact($Matches[1],'D')
    if ($ReplayLogs -and !$guest) { $session = $id }
    if ($id -eq [guid]::Empty -or $session -ne $id) { throw "Wrong $role trial session $id." }

    $summary = Get-Item -LiteralPath "$($log.FullName).summary.txt"
    $report = @(Get-Content -LiteralPath $summary.FullName)
    if ((!$ReplayLogs -and $summary.LastWriteTime -lt $started) -or $report.Count -lt 3 -or
        (Split-Path -Leaf $report[0]) -ne $log.Name -or $report[1] -cne 'exceptions: 0 (0 distinct)' -or
        $report[2] -cne 'no crash') { throw "Missing clean $role exception summary for $($log.Name)." }
    $errorsInGame = @($lines -match '^(?:\[(?:Error|Fatal)\s*:[^\]]+\]\s*)?[\w.]*Exception:|^\[(?:Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\[Tube\] (?:FAIL|ERROR|Probe skipped|Candidate |Other single-tube)')
    if ($errorsInGame.Count) { throw "$role reported $($errorsInGame[0])" }

    if ($Stash) {
        $layout = @($lines -cmatch '^\[Campaign\] Generated seed=')
        if ($layout.Count -ne 1 -or $layout[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=\S+ rooms=\d+ layout=[A-F0-9]{8}$') {
            throw "Expected one seeded $role facility."
        }
        if (!$guest) { $hostLayout = $layout[0] }
        if ($layout[0] -cne $hostLayout) { throw 'Model37 stash peers reached different layouts.' }

        # This is a separate deposit. The guest grid must still credit only
        # its own single item, before the Model37 enters the host account.
        $packs = @($lines -cmatch '^\[Tube\] PASS private extraction ')
        if ($packs.Count -ne 1 -or $packs[0] -cnotmatch "^\[Tube\] PASS private extraction id=([1-9]\d*) added=$([int]$guest)$") {
            throw "Missing isolated $role grid extraction."
        }
        if (!$guest) { $packId = $Matches[1] }
        if ($Matches[1] -ne $packId) { throw 'Private grid item changed between peers.' }
        # The Hub also withdraws the starting loadout before the facility opens.
        $facility = $lines[([array]::IndexOf($lines,$layout[0]))..($lines.Count-1)]
        $events = @($facility -cmatch '^(?:\[Tube\] (?:offered seed=|Model37 extracted |PASS Model37 |PASS private extraction )|\[Stash\] (?:PASS reload host=|Public Hub withdrawal host=True|PASS native host extraction)|\[Orders\] PASS guest tube |\[Info\s+:Multiplayer by LionManOfGod\] PASS (?:campaign layout|Hub capture))')
        $expected = @()
        if (!$guest) {
            $expected += '^\[Stash\] PASS reload host=False items=1$'
            $expected += '^\[Orders\] PASS guest tube and extraction objectives parts=1$'
        }
        $expected += '^' + [regex]::Escape($packs[0]) + '$'
        if (!$guest) {
            $expected += "^\[Tube\] offered seed=(-?[1-9]\d*) $shells$"
            $expected += '^\[Stash\] PASS reload host=True items=1$'
            $expected += '^\[Tube\] Model37 extracted seed=(-?[1-9]\d*) records=1$'
            # Pre-lock archived logs still prove the original round trip only.
            $locked = [bool]($events -cmatch 'Model37 locked withdrawal')
            if (!$ReplayLogs -or $locked) {
                $expected += '^\[Tube\] PASS Model37 locked withdrawal preserved stash and left no shared copy\.$'
            }
            $expected += '^\[Stash\] Public Hub withdrawal host=True$'
            $expected += '^\[Tube\] PASS Model37 stash seed=(-?[1-9]\d*) spent chamber, live buck, spent slug, one durable withdrawal\.$'
            $expected += '^\[Stash\] PASS reload host=True items=1$'
            $expected += '^\[Stash\] PASS native host extraction and saved wallet=40$'
        }
        $expected += '^\[Info\s+:Multiplayer by LionManOfGod\] PASS campaign layout agreement and facility tracking$'
        $expected += '^\[Info\s+:Multiplayer by LionManOfGod\] PASS Hub capture with independent desktop peer$'
        if ($events.Count -ne $expected.Count) { throw "Missing or duplicate $role stash events in $($log.Name)." }
        $seeds = @()
        for ($i=0; $i -lt $expected.Count; $i++) {
            if ($events[$i] -cnotmatch $expected[$i]) { throw "Unexpected $role stash event $($events[$i])" }
            if ($Matches.ContainsKey(1)) { $seeds += $Matches[1] }
        }
        if (!$guest -and ($seeds.Count -ne 3 -or $seeds[0] -ne $seeds[1] -or $seeds[1] -ne $seeds[2])) {
            throw 'Model37 seed changed across host extraction or withdrawal.'
        }
        $proof[$role] = $log.Name
        continue
    }

    $handoff = @($lines -cmatch '^\[CoopTrial\] PASS shared item handoff')
    if ($handoff.Count -ne 1 -or $handoff[0] -cnotmatch '^\[CoopTrial\] PASS shared item handoff id=([1-9]\d*) epoch=([1-9]\d*)$') {
        throw "Missing unique $role handoff identity."
    }
    $item = $Matches[1]
    if (!$guest) { $shared = $handoff[0] }
    if ($handoff[0] -cne $shared) { throw 'Host and guest handoff identities or epochs differ.' }

    # Seed equality is required within each fixture. The handoff uses a new native root.
    $expected = @()
    if (!$guest) {
        $expected += '^\[Tube\] Model37 class=SelfLoadingFirearm '
        $expected += '^\[Tube\] Host handoff shape=True '
        $expected += "^\[Tube\] loaded seed=(-?[1-9]\d*) $shells$"
        $expected += "^\[Tube\] restored seed=(-?[1-9]\d*) $shells$"
        $expected += '^' + [regex]::Escape($travel) + '$'
        $expected += "^\[Tube\] offered seed=(-?[1-9]\d*) $shells$"
        $expected += '^\[CoopTrial\] Native host pickup and release$'
    }
    $expected += "^\[CoopTrial\] Guest acquired item $item$"
    if (!$guest) {
        $expected += "^\[Tube\] guest lift seed=(-?[1-9]\d*) $shells$"
        $expected += "^\[Tube\] recovered seed=(-?[1-9]\d*) $shells$"
    }
    $marker = if ($guest) { $guestReturn } else { $hostReturn }
    $expected += '^' + [regex]::Escape($marker) + '$'
    $expected += '^' + [regex]::Escape($shared) + '$'
    $expected += '^\[Info\s+:Multiplayer by LionManOfGod\] PASS Hub capture with independent desktop peer$'
    $events = @($lines -cmatch '^(?:\[Tube\] (?:Model37 class=|Host handoff shape=|.* seed=|PASS )|\[CoopTrial\] (?:Native host pickup and release|Guest acquired item |PASS shared item handoff)|\[Info\s+:Multiplayer by LionManOfGod\] PASS Hub capture)')
    if ($events.Count -ne $expected.Count) { throw "Missing or duplicate $role trial markers in $($log.Name)." }
    $seeds = @()
    for ($i=0; $i -lt $expected.Count; $i++) {
        if ($events[$i] -cnotmatch $expected[$i]) { throw "Unexpected $role trial event $($events[$i])" }
        if ($Matches.ContainsKey(1)) { $seeds += $Matches[1] }
    }
    if (!$guest -and ($seeds.Count -ne 5 -or $seeds[0] -ne $seeds[1] -or
        $seeds[2] -ne $seeds[3] -or $seeds[2] -ne $seeds[4])) { throw 'Model37 seed changed across restore or handoff.' }
    $proof[$role] = $log.Name
}
$trial = if ($Stash -and $locked) { 'locked withdrawal, rollback and retry' } elseif ($Stash) { 'host extraction and stash withdrawal' } else { 'native travel and handoff' }
Write-Host "PASS Model37 $trial $session $($proof.Host) $($proof.Guest)"
