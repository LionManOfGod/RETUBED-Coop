# Offline evidence only. Supply the host, original guest and restarted guest in order.
param([Parameter(Mandatory)][ValidateCount(3,3)][System.IO.FileInfo[]]$Logs, [switch]$ShortSlides, [switch]$Interrupted, [switch]$Late)
$ErrorActionPreference = 'Stop'
$profiles = @()
$lines = @()
for ($i = 0; $i -lt 3; $i++) {
    $log = Get-Item -LiteralPath $Logs[$i].FullName
    $role = if ($i -eq 0) { 'Host' } else { 'Guest' }
    $text = @(Get-Content -LiteralPath $log.FullName)
    $lines += ,$text
    $profile = @($text -cmatch '^\[Recomp\] user data folder ')
    if ($profile.Count -ne 1 -or $profile[0] -cnotmatch "^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]Pair$role[\\/]profiles[\\/]([a-fA-F0-9-]{36})$") {
        throw "Missing exact $role profile in $($log.Name)."
    }
    $profiles += [guid]::ParseExact($Matches[1],'D')
    $summary = Get-Item -LiteralPath "$($log.FullName).summary.txt"
    $report = @(Get-Content -LiteralPath $summary.FullName -TotalCount 3)
    if ($report.Count -ne 3 -or (Split-Path -Leaf $report[0]) -cne $log.Name -or
        $report[1] -cne 'exceptions: 0 (0 distinct)' -or $report[2] -cne 'no crash' -or
        @($text -cmatch '^\[PortTest\] gap coverage final: ').Count -ne [int](!($Interrupted -and $i -eq 0)) -or
        $text -match '^\[(?:Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\[Rejoin\] (?:FAIL|ERROR)|^\w[\w.]*Exception:') {
        throw "Unclean cold return log $($log.Name)."
    }
    if ($i -eq 1) { $closed = $summary.LastWriteTimeUtc }
}
if ([guid]::Empty -in $profiles -or $profiles[0] -ne $profiles[1] -or $profiles[1] -eq $profiles[2]) {
    throw 'Expected matching original profiles and a fresh reader profile.'
}
# launch.py writes the exception summary after the child exits.
if ($Logs[1].LastWriteTimeUtc -gt $closed -or $closed -ge $Logs[2].CreationTimeUtc) {
    throw 'Original guest shutdown was not complete before the reader launched.'
}
if ($Logs[0].CreationTimeUtc -gt $Logs[1].CreationTimeUtc -or $Logs[0].LastWriteTimeUtc -le $Logs[2].CreationTimeUtc) {
    throw 'Guest processes must belong to the same live host run.'
}
$server,$writer,$reader = $lines
$cut = '^\[Tube\] PASS (?:committed|blocked|interrupted) before acknowledgement'
if ($Interrupted) {
    $commit = @($server -cmatch $cut)
    $pending = @($reader -cmatch $cut)
    if (!$ShortSlides -or $writer -cmatch $cut -or $commit.Count -ne 1 -or $pending.Count -ne 1 -or
        $commit[0] -cnotmatch '^\[Tube\] PASS (?:committed|blocked) before acknowledgement id=([1-9]\d*) seed=-?[1-9]\d*$' -or
        $pending[0] -cne "[Tube] PASS interrupted before acknowledgement id=$($Matches[1])") {
        throw 'Missing or mismatched interruption evidence.'
    }
} elseif ($server -cmatch $cut -or $writer -cmatch $cut -or $reader -cmatch $cut) {
    throw 'Unexpected interruption evidence.'
}
$prefix = '^\[Info\s+:Multiplayer by LionManOfGod\] '
$gap = @($server -cmatch '\[Rejoin\] fresh process ')
if ($gap.Count -ne 1 -or $gap[0] -cnotmatch ($prefix + '\[Rejoin\] fresh process gapMs=(\d+) routes=1$')) {
    throw 'Expected one fresh process route change.'
}
$ms = [long]$Matches[1]
if ($Late -and ($ms -lt 30000 -or $Interrupted)) { throw "Invalid late return, gap $ms ms." }
if (!$Late -and ($ms -lt 3000 -or $ms -ge 30000)) { throw "Cold return outside grace, gap $ms ms." }
$marker = '\[Rejoin\] Shortened four startup waits for the replacement guest\.'
if ($server -cmatch $marker -or $writer -cmatch $marker -or
    @($reader -cmatch $marker).Count -ne [int]$ShortSlides.IsPresent) {
    throw 'Startup timing change must match the requested replacement guest only.'
}
if ($ShortSlides) {
    $previous = -1
    foreach ($step in @(($prefix + $marker + '$'), '^\[Loading\] Waiting for Platform$',
        '^\[Loading\] Loading content$', '^\[Scene\] Begin loading new scene extref://footlong\.base/SceneDef_Hub$')) {
        $eventLines = @($reader -cmatch $step)
        if ($eventLines.Count -ne 1 -or [array]::IndexOf($reader,$eventLines[0]) -le $previous) {
            throw 'Missing, repeated or out-of-order shortened guest startup evidence.'
        }
        $previous = [array]::IndexOf($reader,$eventLines[0])
    }
}
$result = if ($Late) { 'eight drop receipts' } else { 'retained equipment' }
if (@($writer -cmatch ($prefix + '\[Rejoin\] Saved guest return ticket\.$')).Count -ne 1 -or
    @($writer -cmatch ($prefix + '\[Rejoin\] PASS quitting original guest\.$')).Count -ne 1 -or
    @($reader -cmatch ($prefix + '\[Rejoin\] Restored guest position and health\.$')).Count -ne 1 -or
    @($reader -cmatch ($prefix + '\[Rejoin\] PASS preserved guest damage and ' + $result + '\.$')).Count -ne 1 -or
    @($reader -cmatch ($prefix + '\[Rejoin\] PASS live facility tracking resumed\.$')).Count -ne [int](!$Interrupted) -or
    @($server -cmatch ($prefix + '\[Rejoin\] PASS live facility tracking resumed\.$')).Count -ne [int](!$Interrupted)) {
    throw 'Incomplete ticket, shutdown or native guest recovery.'
}
if ($Interrupted) {
    $retained = @($reader -cmatch ($prefix + '\[Rejoin\] PASS preserved guest damage and retained equipment\.$'))
    if ([array]::IndexOf($server,$commit[0]) -le [array]::IndexOf($server,$gap[0]) -or
        [array]::IndexOf($reader,$pending[0]) -le [array]::IndexOf($reader,$retained[0])) {
        throw 'Out-of-order interruption evidence.'
    }
}
if ($Late) {
    $drops = @($server -cmatch '^\[Disconnect\] (Restored personal|Dropped wearable)')
    $gun = @($writer -cmatch '^\[Rejoin\] original pistol ')
    if ($ShortSlides) {
        if ($gun.Count -ne 1 -or $gun[0] -cnotmatch ' seed=(-?\d+) chamber=([1-9]\d*) fired=False .+ rounds=3 live=3 mount=[1-9]\d* ') {
            throw 'Late return changed or retained transferred gear.'
        }
        $seed,$ammo = $Matches[1],$Matches[2]
    } else {
        # The regular drop fixture records the original seed and uses the
        # base M1911A1 with Round_45ACP_FMJ_M1911 in its chamber.
        $sent = @($writer -cmatch '^\[Disconnect\] Sent personal pistol ')
        if ($gun.Count -or $sent.Count -ne 1 -or $sent[0] -cnotmatch '^\[Disconnect\] Sent personal pistol index=1 seed=(-?[1-9]\d*)$') {
            throw 'Late return changed or retained transferred gear.'
        }
        $seed,$ammo = $Matches[1],'3029506943'
    }
    if ($drops.Count -ne 8 -or
        @($drops -ceq "[Disconnect] Restored personal M1911A1 seed=$seed chamber=$ammo rounds=3 mounts=1").Count -ne 1 -or
        @($reader -ceq '[Rejoin] Restored private gear count=0 loose=0').Count -ne 1 -or
        $reader -cmatch '\[Rejoin\] (PASS retained pistol|Retained magazine|PASS preserved guest damage and retained equipment)') {
        throw 'Late return changed or retained transferred gear.'
    }
    $seen = [Collections.Generic.HashSet[int]]::new()
    foreach ($drop in $drops) {
        if ($drop -cnotmatch ' seed=(-?[1-9]\d*)( |$)' -or !$seen.Add([int]$Matches[1]) -or
            [array]::IndexOf($server,$drop) -ge [array]::IndexOf($server,$gap[0])) {
            throw 'Missing, duplicate or delayed transfer.'
        }
    }
    foreach ($shape in @(
        'Restored personal M1911A1_7rd_Magazine seed=-?\d+ chamber= rounds=5 mounts=',
        'Restored personal M1911A1_7rd_Magazine seed=-?\d+ chamber= rounds=2 mounts=',
        'Restored personal MetalContainer_Small seed=-?\d+ chamber= rounds= mounts=',
        'Dropped wearable slot=0 item=\S+ seed=-?\d+',
        'Dropped wearable slot=2 item=\S+ seed=-?\d+',
        'Dropped wearable slot=3 item=\S+ seed=-?\d+',
        'Dropped wearable slot=4 item=\S+ seed=-?\d+')) {
        if (@($drops -cmatch ('^\[Disconnect\] ' + $shape + '$')).Count -ne 1) { throw 'Unexpected late transfer.' }
    }
    Write-Host "PASS late return after $ms ms with eight unique transfers including the original loaded pistol."
    return
}
if ($server -cmatch '^\[Disconnect\] (Restored personal|Dropped wearable)') { throw 'Host transferred retained gear.' }

$sent = @($writer -cmatch '^\[Rejoin\] original pistol ')
$held = @($reader -cmatch '^\[Rejoin\] PASS retained pistol ')
$pistol = 'token=([1-9]\d*) content=[1-9]\d* seed=(-?\d+) chamber=([1-9]\d*) fired=False magazine=([1-9]\d*) magSeed=(-?\d+) rounds=3 live=3 mount=[1-9]\d* mountSeed=-?\d+'
if ($sent.Count -ne 1 -or $held.Count -ne 1 -or $sent[0] -cnotmatch ('^\[Rejoin\] original pistol ' + $pistol + '$') -or
    $held[0] -cne $sent[0].Replace('original pistol','PASS retained pistol')) {
    throw 'Cold restart changed the original loaded pistol or its parts.'
}
$tokens = @($Matches[1])
$seeds = @($Matches[2],$Matches[5])
$ammo,$magazine = $Matches[3],$Matches[4]
# The reader compares each native magazine byte-for-byte with its retained snapshot.
$spares = @($reader -cmatch '^\[Rejoin\] Retained magazine ')
$rounds = @{ '2' = '5'; '4' = '2' }
foreach ($spare in $spares) {
    if ($spare -cnotmatch "^\[Rejoin\] Retained magazine token=([1-9]\d*) content=$magazine seed=(-?\d+) carrier=([24]) ammo=$ammo rounds=(\d+) live=\4$" -or
        $Matches[1] -in $tokens -or $Matches[2] -in $seeds -or $rounds[$Matches[3]] -ne $Matches[4]) {
        throw 'Unexpected spare magazine identity, carrier or ammunition.'
    }
    $tokens += $Matches[1]
    $seeds += $Matches[2]
    $rounds.Remove($Matches[3])
}
if ($rounds.Count) { throw 'Missing retained rig or backpack magazine.' }
Write-Host "PASS fresh process retained the original loaded pistol and both spare magazines after $ms ms."
