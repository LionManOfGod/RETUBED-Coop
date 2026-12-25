[CmdletBinding()]
param([datetime]$VerifySince, [datetime]$VerifyUntil, [guid]$CompletedProfile,
      [ValidateSet('Guest','Host')][string]$InfectedStarter)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$replay = $PSBoundParameters.ContainsKey('VerifySince')
$shuffle = $PSBoundParameters.ContainsKey('CompletedProfile')
$lab = "$project/build/lab"
if ($InfectedStarter) {
    if (!$shuffle) { throw 'Use -InfectedStarter with -CompletedProfile.' }
    . "$PSScriptRoot/InfectedStarter.ps1"
}
if ($PSBoundParameters.ContainsKey('VerifyUntil') -and (!$replay -or $VerifyUntil -le $VerifySince)) {
    throw 'Use -VerifyUntil with an earlier -VerifySince.'
}
if (!$replay) {
    $settings = @{
        RETUBED_COOP_TRIAL_REJOIN = 'write'
        RETUBED_COOP_TRIAL_REPEAT_HANDS = '1'
        RETUBED_COOP_TRIAL_TRAVEL_HANDS = '1'
        RETUBED_COOP_TRIAL_REJOIN_SECOND = '0'
        RETUBED_COOP_TRIAL_SHORT_SLIDES = '1'
        RETUBED_COOP_TRIAL_COLD_RETURN = '1'
        RETUBED_COOP_TRIAL_DISCONNECT = '1'
        RETUBED_COOP_TRIAL_KEEP = '0'
        RETUBED_COOP_TRIAL_MENU = '0'
        RETUBED_COOP_TRIAL_GUN_GRID = '1'
        RETUBED_COOP_TRIAL_SEED = '-2000510018'
    }
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        if (!$settings.ContainsKey($entry.Name)) { $settings[$entry.Name] = $null }
    }
    if ($InfectedStarter) { Set-InfectedSettings $settings $InfectedStarter }
    $previous = @{}
    try {
        foreach ($name in $settings.Keys) {
            $previous[$name] = [Environment]::GetEnvironmentVariable($name)
            if ($InfectedStarter -and $null -eq $settings[$name]) {
                [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
            } else { [Environment]::SetEnvironmentVariable($name,$settings[$name]) }
        }
        $original = [guid]::NewGuid()
        if ($shuffle) {
            $source = "$lab/PairHost/profiles/$CompletedProfile/coop/slot-1"
            if ($InfectedStarter) { Assert-InfectedSource $source }
            $history = @(Get-Content -LiteralPath "$source/run-history.json" -Raw | ConvertFrom-Json)
            if ($history.Count -ne 1 -or $history[0].died -or $history[0].depthLevel -ne 5) {
                throw 'Supply a host profile with one completed six-facility campaign.'
            }
            $dest = New-Item -ItemType Directory -Path "$lab/PairHost/profiles/$original/coop/slot-1"
            foreach ($name in 'run-history.json','WorkOrders.json.gz') {
                Copy-Item -LiteralPath "$source/$name" -Destination $dest.FullName
            }
        }
        $VerifySince = Get-Date
        if ($InfectedStarter) { Invoke-InfectedPair $original }
        else { & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $original -FacilityShuffle:$shuffle }
    } finally {
        foreach ($name in $previous.Keys) {
            if ($null -eq $previous[$name]) { [Environment]::SetEnvironmentVariable($name,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($name,$previous[$name]) }
        }
    }
}

$logs = @()
foreach ($role in 'Host','Guest') {
    $runs = @(Get-ChildItem -LiteralPath "$project/build/lab/Pair$role/logs" -File -Filter 'player_*.log' |
        Where-Object { $_.CreationTime -ge $VerifySince -and (!$VerifyUntil -or $_.CreationTime -lt $VerifyUntil) } |
        Sort-Object CreationTimeUtc)
    if ($runs.Count -ne $(if ($role -eq 'Host') { 1 } else { 3 })) { throw "Unexpected $role process count." }
    $logs += $runs
}

$profiles = @()
$lines = @()
$prefix = '^\[Info\s+:Multiplayer by LionManOfGod\] \[Rejoin\] '
$short = '\[Rejoin\] Shortened four startup waits for the replacement guest\.'
for ($i=0; $i -lt $logs.Count; $i++) {
    $log = $logs[$i]
    $role = if ($i -eq 0) { 'Host' } else { 'Guest' }
    $text = @(Get-Content -LiteralPath $log.FullName)
    $lines += ,$text
    $profile = @($text -cmatch '^\[Recomp\] user data folder ')
    if ($profile.Count -ne 1 -or $profile[0] -cnotmatch "^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]Pair$role[\\/]profiles[\\/]([a-fA-F0-9-]{36})$") {
        throw "Missing exact $role profile in $($log.Name)."
    }
    $profiles += [guid]::ParseExact($Matches[1],'D')
    $folder = [IO.Path]::GetFullPath("$lab/Pair$role/profiles/$($profiles[$i])")
    if ($profile[0] -ne "[Recomp] user data folder (-recomp-userdata): $folder") {
        throw "Unexpected $role profile root in $($log.Name)."
    }
    $summary = Get-Item -LiteralPath "$($log.FullName).summary.txt"
    $report = @(Get-Content -LiteralPath $summary.FullName -TotalCount 3)
    if ($report.Count -ne 3 -or [IO.Path]::GetFullPath($report[0]) -ne $log.FullName -or
        $log.LastWriteTimeUtc -gt $summary.LastWriteTimeUtc -or
        $report[1] -cne 'exceptions: 0 (0 distinct)' -or $report[2] -cne 'no crash' -or
        @($text -cmatch '^\[PortTest\] gap coverage final: ').Count -ne 1 -or
        $text -match '^\[(?:Error|Fatal)\s*:\s*Multiplayer by LionManOfGod\]|^\[Rejoin\] (?:FAIL|ERROR)|^\w[\w.]*Exception:') {
        throw "Unclean shutdown in $($log.Name)."
    }
    if ($i -in 1,2 -and $summary.LastWriteTimeUtc -ge $logs[$i+1].CreationTimeUtc) {
        throw "Overlapping guest lifetimes after $($log.Name)."
    }
    $layout = @($text -cmatch '^\[Campaign\] Generated seed=')
    if ($layout.Count -ne 1 -or $layout[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=\S+ rooms=\d+ layout=[A-F0-9]{8}$') {
        throw "Expected one seeded facility in $($log.Name)."
    }
    if ($shuffle) {
        if ($i -eq 0) {
            $seedHistory = "$lab/PairHost/profiles/$CompletedProfile/coop/slot-1/run-history.json"
            $hostHistory = "$lab/PairHost/profiles/$($profiles[0])/coop/slot-1/run-history.json"
            if (!(Test-Path -LiteralPath $seedHistory) -or !(Test-Path -LiteralPath $hostHistory) -or
                (Get-FileHash -LiteralPath $seedHistory).Hash -ne (Get-FileHash -LiteralPath $hostHistory).Hash -or
                '[Orders] Restored host work orders.' -cnotin $text) {
                throw 'Unverified host Shuffle route or host history.'
            }
            $runs = @(Get-Content -LiteralPath $hostHistory -Raw | ConvertFrom-Json)
            if ($runs.Count -ne 1 -or $runs[0].died -ne $false -or $runs[0].depthLevel -ne 5) {
                throw 'Unverified host Shuffle route without a completed run.'
            }
        } elseif (!(Test-Path -LiteralPath "$lab/PairGuest/profiles/$($profiles[$i])/coop" -PathType Container)) {
            throw 'Unverified host Shuffle route without guest profile evidence.'
        }
        $order = '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
        $route = '[Campaign] Applying host route 1073741827'
        $orderAt = [array]::IndexOf($text,$order)
        $routeAt = [array]::IndexOf($text,$route)
        if ($orderAt -lt 0 -or $orderAt -ge [array]::IndexOf($text,$layout[0]) -or
            @($text -ceq $order).Count -ne 1 -or @($text -cmatch '^\[Campaign\] Applying host route ').Count -ne [int]($i -gt 0) -or
            ($i -gt 0 -and ($routeAt -lt 0 -or $routeAt -ge $orderAt -or
                (Test-Path -LiteralPath "$lab/PairGuest/profiles/$($profiles[$i])/coop/slot-1/run-history.json"))) -or
            $layout[0] -cnotmatch 'FLevel_Bunker1_InfectedReach rooms=' -or
            @($text -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.16\.0\]$').Count -ne 1 -or
            $text -cmatch '^\[(Error|Fatal)\s*:\s*Facility Shuffle\]') {
            throw "Unverified host Shuffle route in $($log.Name)."
        }
    }
    if ($InfectedStarter) {
        $placement = Read-InfectedStarter $text $i $InfectedStarter
        if (!$i) { $hostPlacement = $placement }
        elseif ($placement -cne $hostPlacement) {
            throw 'Invalid Infected Starter placement agreement.'
        }
    }
    if (!$i) { $hostLayout = $layout[0] }
    if ($layout[0] -cne $hostLayout) { throw 'Restart changed the facility layout.' }
    $tickets = @($text -cmatch '\[Rejoin\] Saved guest return ticket\.')
    if ($tickets.Count -ne [int]($i -gt 0) -or ($i -gt 0 -and (
        $tickets[0] -cnotmatch ($prefix + 'Saved guest return ticket\.$') -or
        [array]::IndexOf($text,$tickets[0]) -le [array]::IndexOf($text,$layout[0])))) {
        throw "Missing unique return ticket after layout in $($log.Name)."
    }
    if ($i -lt 2) {
        if ($text -cmatch $short) { throw 'Original launch used shortened startup.' }
        continue
    }
    $last = -1
    foreach ($step in @(('^\[Info\s+:Multiplayer by LionManOfGod\] ' + $short + '$'), '^\[Loading\] Waiting for Platform$',
        '^\[Loading\] Loading content$', '^\[Scene\] Begin loading new scene extref://footlong\.base/SceneDef_Hub$',
        ($prefix + 'Saved guest return ticket\.$'),
        ($prefix + 'Restored guest position and health\.$'),
        '^\[Rejoin\] PASS restored 12 private items with populated belt, rig, pack and headwear\.$',
        ($prefix + 'PASS preserved guest damage and retained equipment\.$'))) {
        $hits = @($text -cmatch $step)
        if ($hits.Count -ne 1 -or [array]::IndexOf($text,$hits[0]) -le $last) {
            throw "Missing, repeated or out-of-order proof in $($log.Name) for $step"
        }
        $last = [array]::IndexOf($text,$hits[0])
    }
}
if ([guid]::Empty -in $profiles -or $profiles[0] -ne $profiles[1] -or
    (!$replay -and $profiles[0] -ne $original) -or @($profiles[1..3] | Sort-Object -Unique).Count -ne 3 -or
    $logs[0].CreationTimeUtc -ge $logs[1].CreationTimeUtc -or $logs[0].LastWriteTimeUtc -le $logs[3].CreationTimeUtc) {
    throw 'Expected one continuous host and three distinct guest launches.'
}
# The launch folders change. Only coop/ follows the same player through both
# returns. Compare its public identity without opening either return ticket.
foreach ($id in $profiles[1..3]) {
    $file = "$lab/PairGuest/profiles/$id/coop/player.id"
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -ne 16) {
        throw 'Missing or malformed hand restart identity.'
    }
    $identity = [guid]::new([IO.File]::ReadAllBytes($file))
    if ($identity -eq [guid]::Empty -or ($id -ne $profiles[1] -and $identity -ne $writerIdentity)) {
        throw 'Changed hand restart identity.'
    }
    if ($id -eq $profiles[1]) { $writerIdentity = $identity }
}
$server,$writer,$first,$second = $lines
$retired = '^\[Rejoin\] PASS same-frame pickup retired one loose coin\.$'
$retirement = @($second -cmatch $retired)
if ($server -cmatch $retired -or $writer -cmatch $retired -or $first -cmatch $retired -or $retirement.Count -ne 1 -or
    [array]::IndexOf($second,$retirement[0]) -le [array]::IndexOf($second,'[Rejoin] PASS restored 12 private items with populated belt, rig, pack and headwear.') -or
    [array]::IndexOf($second,$retirement[0]) -ge $last) {
    throw 'Expected one same-frame grab after the final guest restoration.'
}
$events = @($server -cmatch '\[Rejoin\] (fresh process |PASS four loose pickups )')
if ($events.Count -ne 3 -or $events[1] -cnotmatch '\[Rejoin\] PASS four loose pickups confirmed after restart\.$' -or
    $server -cmatch '^\[Disconnect\] (Restored personal|Dropped wearable)' -or
    @($writer -cmatch ($prefix + 'PASS quitting original guest\.$')).Count -ne 1) {
    throw 'Expected two returns with four loose pickups confirmed between them and no host drops.'
}
$gaps = foreach ($route in 1,2) {
    if ($events[2*($route-1)] -cnotmatch ($prefix + "fresh process gapMs=(\d+) routes=$route$")) {
        throw "Missing route change $route."
    }
    $ms = [long]$Matches[1]
    if ($ms -lt 3000 -or $ms -ge 30000) { throw "Return $route outside grace at $ms ms." }
    $ms
}
$sent = @($writer -cmatch '^\[Rejoin\] original pistol ')
if ($sent.Count -ne 1 -or $sent[0] -cnotmatch '^\[Rejoin\] original pistol token=([1-9]\d*) content=[1-9]\d* seed=-?\d+ chamber=[1-9]\d* fired=False magazine=[1-9]\d* magSeed=-?\d+ rounds=3 live=3 mount=[1-9]\d* mountSeed=-?\d+$') {
    throw 'Missing original loaded pistol.'
}
$pistolToken = $Matches[1]
$coins = @($writer -cmatch '^\[Stack\] Squoin_1 seed=')
$tokens = @{}
foreach ($coin in $coins) {
    if ($coin -cnotmatch '^\[Stack\] Squoin_1 seed=(-?\d+) offline=False simple=True$') { throw 'Invalid original coin.' }
    $tokens.Add($Matches[1],$null)
}
if ($tokens.Count -ne 4) { throw 'Expected four distinct original coins.' }
foreach ($reader in $first,$second) {
    $held = @($reader -cmatch '^\[Rejoin\] PASS retained pistol ')
    if ($held.Count -ne 1 -or $held[0] -cne $sent[0].Replace('original pistol','PASS retained pistol')) {
        throw 'Restored pistol changed across guest launches.'
    }
    $seen = @{}
    foreach ($pickup in @($reader -cmatch '^\[Rejoin\] Hand pickup ')) {
        if ($pickup -cnotmatch '^\[Rejoin\] Hand pickup seed=(-?\d+) token=([1-9]\d*)$') { throw 'Invalid hand pickup.' }
        $seed,$token = $Matches[1],$Matches[2]
        if (!$tokens.ContainsKey($seed) -or $seen.ContainsKey($seed) -or $token -eq $pistolToken -or
            $token -in $seen.Values -or ($tokens[$seed] -and $tokens[$seed] -ne $token)) {
            throw 'Hand pickup duplicated or changed identity.'
        }
        $tokens[$seed] = $seen[$seed] = $token
    }
    if ($seen.Count -ne 4) { throw 'Missing restored hand pickups.' }
}
Write-Host "PASS four loose coins and loaded pistol survived two fresh guests after $($gaps -join ' and ') ms. Logs $($logs.Name -join ', ')"
if ($InfectedStarter) { Write-Host "PASS Infected Starter rescued=$InfectedStarter $hostPlacement" }
