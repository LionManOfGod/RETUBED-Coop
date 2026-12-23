[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Session,
    [int]$First = 0,
    [switch]$Shortcut,
    # Optional historical host and guest log names, in that order.
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs,
    [switch]$FacilityShuffle,
    [switch]$AllowLoggedExceptions,
    [switch]$AutoGrid,
    # Pin fresh logs without opting into legacy archive allowances.
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$FreshLogs
)
$ErrorActionPreference = 'Stop'
if ($AutoGrid -and $First -ne 0) { throw '-AutoGrid requires stage 0 in both logs.' }
if ($AllowLoggedExceptions -and !$ReplayLogs) { throw 'Use -AllowLoggedExceptions only with explicit archival -ReplayLogs.' }
if ($FreshLogs -and $ReplayLogs) { throw 'Choose fresh or historical logs.' }
$selectedLogs = if ($FreshLogs) { $FreshLogs } else { $ReplayLogs }
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$baseline = $null

# Independently reproduce Facility Shuffle 1.13.0's five movable floors.
# The sixth floor remains Bridge even when resuming partway through the run.
function Get-ExpectedShuffleOrder([int]$Seed) {
    $random = [System.Random]::new(($Seed -bxor 0x53a7162d))
    $order = @(0,1,2,3,4,5)
    do {
        for ($i=4; $i -gt 0; $i--) {
            $j = $random.Next($i+1)
            $order[$i],$order[$j] = $order[$j],$order[$i]
        }
    } while (($order -join ',') -eq '0,1,2,3,4,5')
    $order
}

function Get-AutoGridProof([string]$Role,[string[]]$Lines) {
    $left = @($Lines -cmatch '^\[Tube\] PASS left private item=')
    if ($left.Count -ne 1 -or $left[0] -cnotmatch '^\[Tube\] PASS left private item=([1-9]\d*) stored for exit\.$') {
        throw "Missing or repeated $Role private grid item at exit."
    }
    $item = $Matches[1]
    $stored = if ($Role -eq 'Host') { "[Tube] Shared pack $item stored=True" } else { "[Tube] Stored guest pack $item" }
    $expected = @(
        "[Tube] PASS full grid returned pack id=$item"
        $stored
        "[Tube] PASS shared grid withdrawal id=$item"
        $stored
        $left[0]
    )
    if ($Role -eq 'Host') { $expected += "[Tube] PASS exit committed stored guest item=$item." }
    elseif (!$ReplayLogs -or ($Lines -cmatch '^\[Tube\] PASS purged guest preview')) {
        if ($env:RETUBED_COOP_TRIAL_GRID_LATE_DRAW -eq '1' -or ($ReplayLogs -and ($Lines -cmatch '^\[Tube\] PASS drew guest preview'))) {
            $expected += "[Tube] PASS drew guest preview item=$item during departure."
        }
        $expected += "[Tube] PASS purged guest preview item=$item before native travel."
    }
    # A direct send and a second commitment must both fail this proof.
    $events = @($Lines -cmatch '^\[Tube\] (Shared pack \d+ stored=True|Stored guest pack |PASS (full grid returned|shared grid withdrawal|left private item|drew guest preview|purged guest preview|exit committed|private extraction))')
    $start = @($Lines -cmatch "^\[Tube\] Testing pack $item at ")
    $exit = @($Lines -cmatch '^\[Transit\] Saved scores levels=1 ')
    if ($start.Count -ne 1 -or $exit.Count -ne 1 -or
        (Compare-Object $expected $events -CaseSensitive -SyncWindow 0) -or
        [array]::IndexOf($Lines,$start[0]) -ge [array]::IndexOf($Lines,$events[0]) -or
        [array]::IndexOf($Lines,$events[-1]) -ge [array]::IndexOf($Lines,$exit[0])) {
        throw "Incorrect $Role private grid sequence or exit credit for item $item."
    }
    return $left[0]
}

function Get-ShortcutProof([string]$Role,[string[]]$Lines,[string[]]$Route,[bool]$Legacy) {
    if ($First -ne 0 -or $Route.Count -ne 5 -or $Route[1] -cnotmatch 'biome=0 floor=2 .*level=(\S+)$' -or
        (!$FacilityShuffle -and $Matches[1] -cnotlike '*Warehouses')) {
        throw "Missing guest shortcut to floor 2 in $Role."
    }
    $arrival = "[Campaign] PASS alternate route 0/2 $($Matches[1])"
    $cards = @($Lines -cmatch '^\[CardTrial\] Trying ')
    if ($cards.Count -ne 1 -or $cards[0] -cnotmatch '^\[CardTrial\] Trying SecCard_L0 then SecCard_\S+ on \S+' -or
        $cards[0] -cmatch ' then SecCard_L0 ') { throw "Invalid $Role shortcut cards." }
    $expected = @($cards[0],'[CardTrial] Rejected L0 and retained grip')
    if ($Role -eq 'Host' -and !$Legacy) { $expected += '[CardTrial] PASS downed guest blocked with valid held card' }
    $expected += '[CardTrial] PASS guest keycard rejected then accepted once'
    if ($Role -eq 'Host') {
        $expected += '[Campaign] PASS locked exit rejected for host and guest.'
        if (!$Legacy) { $expected += '[Campaign] PASS downed host cannot use unlocked exit.' }
    }
    $expected += $arrival
    $events = @($Lines -cmatch '^\[CardTrial\] (Trying |Rejected |PASS )|^\[Campaign\] PASS (locked exit |downed host |alternate route )')
    if ((Compare-Object $expected $events -CaseSensitive -SyncWindow 0) -or
        [array]::IndexOf($Lines,$events[0]) -le [array]::IndexOf($Lines,$Route[0]) -or
        [array]::IndexOf($Lines,$arrival) -ge [array]::IndexOf($Lines,$Route[1])) {
        throw "Missing or out-of-order $Role keycard or exit evidence."
    }
    return $cards[0]
}

foreach ($role in @('Host','Guest')) {
    $folder = "$lab/Pair$role/logs"
    if ($selectedLogs) {
        $log = Get-Item -LiteralPath (Join-Path $folder $selectedLogs[[int]($role -eq 'Guest')])
    } else {
        $log = Get-ChildItem "$folder/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "$Session" -Quiet)) {
        throw "$role log does not match the trial profile."
    }
    $lines = Get-Content -LiteralPath $log.FullName
    $errorsInGame = @($lines -match '^(?:\[(?:Error|Fatal)\s*:[^\]]+\]\s*)?[\w.]*Exception:')
    if ($errorsInGame.Count) {
        $issue = "$role logged $($errorsInGame.Count) exception(s) in $($log.Name). First was $($errorsInGame[0])"
        if (!$AllowLoggedExceptions) { throw $issue }
        Write-Warning "Diagnostic replay only. $issue"
    }
    $route = @($lines -match '^\[Route\] step=')
    $records = @($lines -match '^(\[Route\] step=|\[Campaign\] (Doors=|Generated seed=))')
    if (!$route.Count -or $records.Count -ne 3 * $route.Count) { throw "Unverified $role facility layout." }
    if ($First -eq 0 -and $env:RETUBED_COOP_TRIAL_DRONE -eq '1') {
        $marker = if ($role -eq 'Host') {
            '[Drone] PASS host moved and retired native hostile drone.'
        } else {
            '[Drone] PASS guest removed native hostile and followed and retired passive drone.'
        }
        $arrival = [array]::IndexOf($lines,$route[0])
        $departure = [array]::IndexOf($lines,$route[1])
        $again = if ($role -eq 'Host') {
            '[Drone] PASS host re-enabled the original native drone with ID 1.'
        } else {
            '[Drone] PASS guest expired and restored the same drone ID before retirement.'
        }
        $drone = [array]::IndexOf($lines,$marker)
        $reactivation = [array]::IndexOf($lines,$again)
        if (@($lines -ceq $again).Count -ne 1 -or $reactivation -le $arrival -or $reactivation -ge $drone) {
            throw "Missing $role drone reactivation during stage 0."
        }
        if (@($lines -ceq $marker).Count -ne 1 -or $drone -le $arrival -or $drone -ge $departure) {
            throw "Expected exactly one $role drone trial result during stage 0."
        }
    }
    $proof = @()
    if ($AutoGrid) {
        $proof += Get-AutoGridProof $role $lines
        $actors = @($lines -cmatch '^\[Campaign\] PASS facility actors ')
        if ($actors.Count -ne $route.Count) { throw "Missing or repeated $role actor checks." }
    }
    if ($FacilityShuffle) {
        $seeds = @($lines -cmatch '^\[Info\s*:\s*Facility Shuffle\] Seed ')
        if (@($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.13\.0\]$').Count -ne 1 -or
            @($lines -cmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$').Count -ne 1 -or
            @($lines -match '^\[(Error|Fatal)\s*:\s*Facility Shuffle\]').Count -or
            $seeds.Count -ne 1 -or $seeds[0] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Seed (-?\d+): .+$') {
            throw "Missing or failed $role Facility Shuffle 1.13.0 initialization or run."
        }
        $shuffleSeed = [int]$Matches[1]
        $order = @(Get-ExpectedShuffleOrder $shuffleSeed)
        $announced = @($lines -cmatch '^\[Campaign\] Facility Shuffle order=')
        if ($announced.Count -ne 1 -or $announced[0] -cne "[Campaign] Facility Shuffle order=$($order -join ',')") {
            throw "Wrong $role shuffle permutation for seed $shuffleSeed."
        }
        $proof += $announced[0]
        $resumes = @($lines -cmatch '^\[Transit\] Resuming ')
        $scores = @($lines -cmatch '^\[Transit\] Restored scores ')
        if ($First -gt 0) {
            if ($resumes.Count -ne 1 -or $scores.Count -ne 1 -or
                $scores[0] -cnotmatch "^\[Transit\] Restored scores levels=$First total=-?\d+$" -or
                $resumes[0] -cnotmatch "^\[Transit\] Resuming ([a-f0-9]{32}) step=$First seed=$shuffleSeed destination=(\S+) levelSeed=(-?\d+) leases=\d+$") {
                throw "Missing $role shuffled checkpoint or restored scores."
            }
            $destination = $Matches[2]
            $proof += "$($Matches[1]) $destination $($Matches[3])"
        } elseif ($resumes.Count -or $scores.Count) { throw "Unexpected $role shuffle resume." }
    }
    if ($Shortcut) {
        # The original shortcut recording predates both downed checks and multi-button counts.
        $legacy = $ReplayLogs -and $records[1] -cnotmatch ' multi='
        $proof += Get-ShortcutProof $role $lines $route $legacy
    }
    $locations = @{}
    for ($i=0; $i -lt $route.Count; $i++) {
        if ($route[$i] -notmatch '^\[Route\] step=(\d+) count=(\d+) biome=(\d+) floor=(\d+) last=(True|False) level=(.+)$') {
            throw "Invalid route record in $role."
        }
        $step = [int]$Matches[1]
        $count = [int]$Matches[2]
        $biome = [int]$Matches[3]
        $floor = [int]$Matches[4]
        $last = $Matches[5] -eq 'True'
        $level = $Matches[6]
        $door = $records[3*$i+1]
        $layout = $records[3*$i+2]
        # Older logs omit multi. Keep the whole line in the proof so a
        # peer missing that field or reporting another count cannot pass.
        if ($records[3*$i] -cne $route[$i] -or
            $door -cnotmatch '^\[Campaign\] Doors=(\d+) controls=(\d+)(?: multi=(\d+))?$' -or
            (!$ReplayLogs -and !$Matches.ContainsKey(3)) -or
            [int]$Matches[3] -gt [int]$Matches[1] -or 2 * [int]$Matches[3] -gt [int]$Matches[2]) {
            throw "Invalid $role door table at step $step."
        }
        if ($layout -cnotmatch '^\[Campaign\] Generated seed=-?\d+ level=(.+) rooms=[1-9]\d* layout=([0-9A-F]{8})$' -or
            $Matches[1] -cne $level -or $Matches[2] -eq '00000000') {
            throw "Invalid $role facility fingerprint at step $step."
        }
        $location = "$biome/$floor"
        if ($FacilityShuffle) {
            if ($count -ne 6 -or $biome -ne 0 -or $floor -ne ($step+[int]($Shortcut -and $i -gt 0)) -or
                !$layout.StartsWith("[Campaign] Generated seed=$shuffleSeed level=") -or
                ($First -gt 0 -and $i -eq 0 -and $level -cne $destination) -or
                $level -cnotmatch '^extref://footlong\.base/(?:FacilityLevel/)?FLevel_Bunker([1-6])_\w+$' -or
                [int]$Matches[1] -ne 1+$order[$floor]) {
                throw "Wrong $role shuffled facility at step $step in $location."
            }
        }
        if ($Shortcut -and ($biome -ne 0 -or $floor -ne ($i+[int]($i -gt 0)))) { throw "Wrong shortcut stage at $step." }
        if ($step -ne $First+$i -or $count -ne $First+$route.Count+[int]$Shortcut.IsPresent -or $locations.ContainsKey($location) -or
            $last -ne ($i -eq $route.Count-1)) { throw "Skipped or repeated $role stage $step at $location." }
        $locations[$location] = $true
        if ($step -gt 0 -and @($lines -like "*PASS whole party reached next facility step=$step *").Count -ne 1) {
            throw "Missing arrival for $role at step $step."
        }
        if (!$last -and @($lines -match "^\[Transit\] Saved scores levels=$($step+1) ").Count -ne 1) {
            throw "Missing $role score checkpoint at step $step."
        }
        if ($AutoGrid) {
            if ($actors[$i] -cnotmatch '^\[Campaign\] PASS facility actors replicated=([1-9]\d*) guestCopiesRemoved=(\d+)$' -or
                ([int]$Matches[2] -gt 0) -ne ($role -eq 'Guest')) {
                throw "Invalid $role actor evidence at step $step."
            }
            # The guest may generate a different number of native copies.
            $proof += "step=$step replicated=$($Matches[1])"
        }
        $proof += "$($route[$i]) $door $layout"
    }
    $transitions = $route.Count-1
    if (@($lines -match '^\[Transit\] Saved scores').Count -ne $transitions -or
        @($lines -match 'PASS party extracted to Hub with full health and private stash').Count -ne 1) {
        throw "Missing $role scoreboard or extraction."
    }
    if ($role -eq 'Host') {
        $baseline = $proof
        $hostLog = $log.FullName
        $gear = $null
        $starter = $null
        $stage = -1
        $seen = @()
        foreach ($line in $lines) {
            if ($line -match '^\[Route\] step=(\d+) ') {
                $stage = [int]$Matches[1]
                $seen = @()
            } elseif ($line -match '^\[Carry\] Restored .* content=(.+ instance=-?\d+)$') {
                $seen += $Matches[1]
                if ($stage -eq 0) { $starter = $Matches[1] }
            } elseif ($line -match '^\[Campaign\] PASS whole party reached next facility step=(\d+) ') {
                if ($stage -ne [int]$Matches[1] -or $seen.Count -ne 3 -or
                    @($seen | Sort-Object -Unique).Count -ne 3 -or ($starter -and $starter -notin $seen)) {
                    throw "Incomplete or duplicated shared gear at step $stage."
                }
                if ($gear -and (Compare-Object $gear $seen)) { throw "Shared item identities changed at step $stage." }
                $gear = $seen
            }
        }
        if (!$First -and !$starter) { throw 'Missing starter weapon.' }
    } elseif (Compare-Object $baseline $proof -SyncWindow 0 -CaseSensitive) { throw 'Party route or layouts diverged.' }
    Write-Host "PASS $role visited $($route.Count) facilities ending at $location in $($log.Name)"
}
& "$PSScriptRoot/VerifyRunHistory.ps1" -Session $Session -HostLog $hostLog -Stage $floor -Biome $biome
if ($AutoGrid) { Write-Host 'PASS both peers left the same item stored and the host credited it once on exit.' }
Write-Host 'PASS party reached the last campaign facility and extracted together.'
