[CmdletBinding()]
param([datetime]$VerifySince, [switch]$KeepEquipment, [switch]$Stacks, [switch]$HandStacks, [switch]$PrivateGrid, [switch]$OfflineHost, [switch]$SecondFacility, [switch]$ParkedReward, [switch]$VerifyDrops, [switch]$EarlyReturn, [datetime]$VerifyUntil, [switch]$ColdReturn, [switch]$ShortSlides)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if ($PSBoundParameters.ContainsKey('VerifyUntil') -and
    (!$PSBoundParameters.ContainsKey('VerifySince') -or $VerifyUntil -le $VerifySince)) {
    throw 'Use -VerifyUntil only with an earlier -VerifySince to replay an archived pair.'
}
if ($HandStacks) {
    if ($Stacks) { throw 'Use either -Stacks or -HandStacks per trial.' }
    $SecondFacility = $true
}
if ($VerifyDrops -and $KeepEquipment) { throw 'Drop verification requires a transfer.' }
if ($EarlyReturn -and $KeepEquipment) { throw 'Early return requires normal equipment drops.' }
if ($ShortSlides -and !$ColdReturn) { throw 'Use -ShortSlides only with -ColdReturn.' }
if ($ColdReturn -and ($KeepEquipment -or $VerifyDrops -or $EarlyReturn -or $SecondFacility)) {
    throw 'Cold return requires first-facility normal drops and a single interruption.'
}
$variables = @{
    RETUBED_COOP_TRIAL_REPEAT_HANDS = 0
    RETUBED_COOP_TRIAL_SHORT_SLIDES = [int]$ShortSlides.IsPresent
    RETUBED_COOP_TRIAL_COLD_RETURN = [int]$ColdReturn.IsPresent
    RETUBED_COOP_TRIAL_EARLY_RETURN = [int]$EarlyReturn.IsPresent
    RETUBED_COOP_TRIAL_VERIFY_DROPS = [int]$VerifyDrops.IsPresent
    RETUBED_COOP_TRIAL_TRAVEL_HANDS = [int]$HandStacks.IsPresent
    RETUBED_COOP_TRIAL_REJOIN_STACKS = [int]$Stacks.IsPresent
    RETUBED_COOP_TRIAL_REJOIN = 'write'
    RETUBED_COOP_TRIAL_PARKED_REWARD = [int]$ParkedReward.IsPresent
    RETUBED_COOP_TRIAL_REJOIN_SECOND = [int]$SecondFacility.IsPresent
    RETUBED_COOP_TRIAL_MENU = '0'
    RETUBED_COOP_TRIAL_REJOIN_GRID = [int]$PrivateGrid.IsPresent
    RETUBED_COOP_TRIAL_KEEP = [int]$KeepEquipment.IsPresent
    RETUBED_COOP_TRIAL_SEED = '-2000510018'
    RETUBED_COOP_TRIAL_GUN_GRID = '1'
    RETUBED_COOP_TRIAL_DISCONNECT = '1'
}
$previous = @{}
try {
    foreach ($name in $variables.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $variables[$name])
    }
    if ($PSBoundParameters.ContainsKey('VerifySince')) {
        $started = $VerifySince
    } else {
        $started = Get-Date
        $original = [guid]::NewGuid()
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $original
    }
    $logs = @()
    foreach ($role in @('Host','Guest')) {
        $sessions = @(Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" |
            Where-Object { $_.CreationTime -ge $started -and (!$VerifyUntil -or $_.CreationTime -lt $VerifyUntil) } | Sort-Object CreationTime)
        if ($sessions.Count -ne $(if ($role -eq 'Host') { 1 } else { 2 })) {
            throw "Unexpected $role process count."
        }
        $logs += $sessions
    }
    if ($ColdReturn) { & "$PSScriptRoot/ColdReturnProof.ps1" -Logs $logs -ShortSlides:$ShortSlides }
    $required = @(
        'Reconnected to standing avatar.',
        '[Rejoin] PASS quitting original guest.',
        '[Rejoin] PASS preserved guest damage and eight drop receipts.'
    )
    if ($Stacks -or $HandStacks) { $required[2] = '[Rejoin] PASS preserved guest damage and twelve drop receipts.' }
    if ($KeepEquipment -or $ColdReturn) { $required[2] = '[Rejoin] PASS preserved guest damage and retained equipment.' }
    for ($i=0; $i -lt $logs.Count; $i++) {
        if (!(Select-String -LiteralPath $logs[$i].FullName -SimpleMatch $required[$i] -Quiet)) {
            throw "Missing $($required[$i]) in $($logs[$i].Name)"
        }
    }
    foreach ($proof in 'PASS parked guest excluded from threat memory.', 'PASS only a fresh sighting targets the reconnected guest.') {
        if (!(Select-String -LiteralPath $logs[0].FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
    }
    if ($VerifyDrops) {
        $visuals = @(Select-String -LiteralPath $logs[0].FullName -Pattern '^\[Look\] PASS destroyed ([1-9]\d*) dropped avatar objects\.$')
        if ($visuals.Count -ne 1 -or
            !(Select-String -LiteralPath $logs[0].FullName -SimpleMatch '[Look] PASS no dropped gear after two appearance passes' -Quiet)) {
            throw 'Missing visual cleanup proof for transferred gear.'
        }
        Write-Host "PASS destroyed $($visuals[0].Matches[0].Groups[1].Value) dropped avatar objects and kept their slots clear."
    }
    if ($ParkedReward) {
        $totals = ' (cash=\d+ xp=\d+ meat=\d+ metal=\d+ mustard=\d+)'
        $paid = @(Select-String -LiteralPath $logs[0].FullName -Pattern ('PASS parked reward' + $totals))
        $resumed = @(Select-String -LiteralPath $logs[2].FullName -Pattern ('PASS resumed reward' + $totals))
        if ($paid.Count -ne 1 -or $resumed.Count -ne 1 -or
            $paid[0].Matches[0].Groups[1].Value -ne $resumed[0].Matches[0].Groups[1].Value) {
            throw 'Rejoined guest reward differs from the parked account.'
        }
        Write-Host 'PASS rejoined guest received the full parked reward once.'
    }
    if ($PrivateGrid) {
        $parked = @(Select-String -LiteralPath $logs[1].FullName -Pattern '\[Tube\] PASS parked private pistol id=(\d+)')
        $returned = @(Select-String -LiteralPath $logs[0].FullName -Pattern '\[Tube\] PASS restarted guest returned original loaded pistol id=(\d+)')
        if ($parked.Count -ne 1 -or $returned.Count -ne 1 -or
            $parked[0].Matches[0].Groups[1].Value -ne $returned[0].Matches[0].Groups[1].Value) {
            throw 'Private pistol identity changed during restart.'
        }
        Write-Host 'PASS private extractor returned original loaded pistol on guest restart.'
    }
    $first = $null
    $layouts = foreach ($log in $logs) {
        if ($SecondFacility -and (Select-String -LiteralPath $log.FullName -SimpleMatch 'at Footlong.FacilitySpawnRoom.WaitAndGiveEquipment' -Quiet)) {
            throw "Starter equipment was still loading during travel in $log"
        }
        $matchesInLog = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Campaign\] Generated seed=')
        $count = if ($SecondFacility -and $log.FullName -ne $logs[2].FullName) { 2 } else { 1 }
        if ($matchesInLog.Count -ne $count) { throw "Unexpected facility generation in $log" }
        if ($count -eq 2) {
            if (!$first) { $first = $matchesInLog[0].Line }
            if ($matchesInLog[0].Line -ne $first -or $matchesInLog[1].Line -eq $first) {
                throw 'Peers did not travel together to a distinct second facility.'
            }
        }
        $matchesInLog[-1].Line
    }
    if ($HandStacks) {
        foreach ($peer in $logs[0..1]) {
            $rows = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[TravelHand\] stage=([01]) side=([01]) members=(-?\d+,-?\d+)$')
            if ($rows.Count -ne 4) { throw "Missing hand stacks in $peer" }
            foreach ($stage in 0,1) {
                if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch "[TravelHand] PASS remote meshes on both hands stage=$stage" -Quiet)) {
                    throw "Missing remote hand meshes on stage $stage in $peer"
                }
            }
            foreach ($side in 0,1) {
                $start = $rows[$side].Matches[0].Groups
                $end = $rows[$side+2].Matches[0].Groups
                if ($start[1].Value -ne '0' -or $end[1].Value -ne '1' -or $start[2].Value -ne "$side" -or
                    $end[2].Value -ne "$side" -or $start[3].Value -ne $end[3].Value) {
                    throw "Hand $side stack changed during travel in $peer"
                }
            }
        }
        Write-Host 'PASS both players retained each stack in its original hand.'
    }
    if ($SecondFacility -and $Stacks) {
        foreach ($peer in $logs[0..1]) {
            $rows = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[TravelStack\] stage=([01]) (carrier=[34] seed=-?\d+ members=-?\d+,-?\d+)$')
            if ($rows.Count -ne 4) { throw "Missing travel stacks in $peer" }
            foreach ($i in 0,1) {
                $start = $rows[$i].Matches[0].Groups
                $end = $rows[$i+2].Matches[0].Groups
                if ($start[1].Value -ne '0' -or $end[1].Value -ne '1' -or $start[2].Value -ne $end[2].Value) {
                    throw "Stack changed during travel in $peer"
                }
            }
        }
        if (!$KeepEquipment -and !(Select-String -LiteralPath $logs[0].FullName -SimpleMatch '[TravelStack] PASS single receipt preserved the other backpack coin.' -Quiet)) {
            throw 'Missing partial cleanup proof.'
        }
        Write-Host 'PASS both players carried their original belt and backpack stacks to the second facility.'
    }
    if ($SecondFacility -and @(Select-String -LiteralPath $logs[1].FullName -SimpleMatch 'Saved guest return ticket.').Count -ne 2) {
        throw 'Guest failed to replace the original ticket.'
    }
    if (@($layouts | Sort-Object -Unique).Count -ne 1) { throw 'Restart generated a different level.' }
    $drops = @(Select-String -LiteralPath $logs[0].FullName -Pattern '^\[Disconnect\] (Restored personal|Dropped wearable).* seed=(-?\d+)')
    if ($EarlyReturn) {
        $gap = @(Select-String -LiteralPath $logs[0].FullName -Pattern 'PASS early same-route return gapMs=(\d+)')
        $parks = @(Select-String -LiteralPath $logs[0].FullName -SimpleMatch 'Keeping disconnected avatar in level.')
        $anchor = @(Select-String -LiteralPath $logs[1].FullName -SimpleMatch 'PASS early anchor restored with damage and no drops.')
        if ($gap.Count -ne 1 -or $anchor.Count -ne 1 -or $parks.Count -ne 2 -or
            $parks[0].LineNumber -ge $gap[0].LineNumber -or $gap[0].LineNumber -ge $parks[1].LineNumber -or
            !$drops.Count -or $drops[0].LineNumber -le $parks[1].LineNumber) {
            throw 'Expected two outages with transfers only after the second parking.'
        }
        foreach ($proof in 'PASS parked guest excluded from threat memory.', 'PASS only a fresh sighting targets the reconnected guest.') {
            if (@(Select-String -LiteralPath $logs[0].FullName -SimpleMatch $proof).Count -ne 2) {
                throw "Expected both outages to pass $proof"
            }
        }
        $identity = 'token=(\d+) seed=(-?\d+) hands=(\d+) health=([\d.,]+)'
        $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern ("^\[EarlyReturn\] before " + $identity + '$'))
        $after = @(Select-String -LiteralPath $logs[1].FullName -Pattern ("^\[EarlyReturn\] PASS retained " + $identity + ' rounds=3 mounts=1$'))
        if ($before.Count -ne 1 -or $after.Count -ne 1 -or $before[0].LineNumber -ge $after[0].LineNumber -or
            ($before[0].Matches[0].Groups[1..4].Value -join '/') -ne ($after[0].Matches[0].Groups[1..4].Value -join '/')) {
            throw 'Early return changed the native guest pistol or its holder.'
        }
        $seed = $before[0].Matches[0].Groups[2].Value
        if (@($drops.Line -match "Restored personal M1911A1 seed=$seed chamber=[1-9]\d* rounds=3 mounts=1$").Count -ne 1) {
            throw "Expected exactly one late drop of the original loaded pistol $seed."
        }
        $ms = [long]$gap[0].Matches[0].Groups[1].Value
        if ($ms -lt 7500 -or $ms -ge 30000) { throw "Unexpected host gap of $ms ms." }
        Write-Host "PASS early return after $ms ms before full restart and equipment drops."
    }
    if ($OfflineHost -and !$PSBoundParameters.ContainsKey('VerifySince')) {
        $profiles = "$project/build/lab/PairGuest/profiles"
        $fresh = [guid]::NewGuid()
        $dest = New-Item -ItemType Directory -Path "$profiles/$fresh"
        Copy-Item -LiteralPath "$profiles/$original/coop" -Destination $dest.FullName -Recurse
        $env:RETUBED_COOP_TRIAL_REJOIN = 'offline'
        $env:RETUBED_COOP_TRIAL_MENU = '1'
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -HostAddress '127.0.0.1' -Session $fresh
    }
    if ($KeepEquipment -or $ColdReturn) {
        if ($drops.Count) { throw 'Retained equipment also dropped in the world.' }
        if ($HandStacks) {
            $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern '^\[Stack\] \S+ seed=(-?\d+) offline=False simple=True')
            $after = @(Select-String -LiteralPath $logs[2].FullName -Pattern '^\[Rejoin\] Hand pickup seed=(-?\d+) token=(\d+)')
            if ($before.Count -ne 4 -or $after.Count -ne 4) { throw 'Missing hand pickups.' }
            foreach ($coin in $before) {
                $seed = $coin.Matches[0].Groups[1].Value
                if (@($after | Where-Object { $_.Matches[0].Groups[1].Value -eq $seed }).Count -ne 1) {
                    throw "Wrong hand pickup count for $seed"
                }
            }
            Write-Host 'PASS four original handheld coins returned as nearby pickups.'
        }
        if ($Stacks) {
            $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern '^\[Stack\] \S+ seed=(-?\d+) offline=False simple=True')
            $after = @(Select-String -LiteralPath $logs[2].FullName -Pattern '^\[Rejoin\] Stack seed=(-?\d+) carrier=([234]) grid=(True|False)')
            if ($before.Count -ne 4 -or $after.Count -ne 4) { throw 'Missing stack members.' }
            for ($i=0; $i -lt 4; $i++) {
                $seed = $before[$i].Matches[0].Groups[1].Value
                $match = @($after | Where-Object { $_.Matches[0].Groups[1].Value -eq $seed })
                if ($match.Count -ne 1 -or ($match[0].Matches[0].Groups[2].Value -eq '4') -ne ($i -ge 2) -or
                    [bool]::Parse($match[0].Matches[0].Groups[3].Value) -ne ($i -ge 2)) { throw "Incorrect placement of $seed" }
            }
            Write-Host 'PASS two intact native stacks with all four original seeds.'
        }
        Write-Host 'PASS live guest restart with retained equipment and no host drops.'
        return
    }
    if ($Stacks -or $HandStacks) {
        $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern '^\[Stack\] \S+ seed=(-?\d+) offline=False simple=True')
        $seeds = @($drops | ForEach-Object { $_.Matches[0].Groups[2].Value })
        if ($before.Count -ne 4 -or $drops.Count -ne 12 -or @($seeds | Sort-Object -Unique).Count -ne 12 -or
            !(Select-String -LiteralPath $logs[2].FullName -SimpleMatch '[Rejoin] Restored private gear count=0 loose=0' -Quiet)) {
            throw 'Expected twelve distinct drops and no retained gear.'
        }
        foreach ($member in $before) {
            if ($member.Matches[0].Groups[1].Value -notin $seeds) { throw 'Missing stack member.' }
        }
        Write-Host 'PASS all four stack members among twelve drops, no restored duplicates.'
        return
    }
    if ($drops.Count -ne 8 -or @($drops | ForEach-Object { $_.Matches[0].Groups[2].Value } | Sort-Object -Unique).Count -ne 8) {
        throw 'Expected eight distinct host drops.'
    }
    Write-Host 'PASS live host, original guest, restarted guest, identical facility and eight distinct host drops.'
} finally {
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name])
    }
}
