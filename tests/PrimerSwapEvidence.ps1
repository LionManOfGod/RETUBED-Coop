# Disposable archived files only. No launcher, account or player data is copied.
[CmdletBinding()]
param([string]$Verifier = "$PSScriptRoot/CheckPrimerSwap.ps1")
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'primer-replay-' + [guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$files = 'player_20261222_021439.log','player_20261222_021451.log'
$pairId = [guid]::NewGuid()
$wrongId = [guid]::NewGuid()
$identity = 'gun=-771 mag=214'
$badShape = 'Invalid original primer order or repeated event.'
$badTransfer = 'Primer order, native drop, removal or same-seed survivor mismatch.'
$badLayout = 'Invalid primer campaign layout.'
$badGuest = 'Invalid Guest primer evidence.'
$badHost = 'Invalid Host primer evidence.'
$accepted = 0
$rejected = 0

function Test-PrimerReplay([string]$Fault,[string]$Expected,[switch]$Foreign,[switch]$Retry,[switch]$Loose,[switch]$Physical) {
    foreach ($role in 'Host','Guest') {
        $isGuest = $role -eq 'Guest'
        $root = [IO.Path]::GetFullPath("$fixture/build/lab/Pair$role")
        $logs = [IO.Directory]::CreateDirectory("$root/logs").FullName
        $path = Join-Path $logs $files[[int]$isGuest]
        $summary = @($path,'exceptions: 0 (0 distinct)','no crash')
        $event = @(
            "[Recomp] user data folder (-recomp-userdata): $root\profiles\$pairId"
            '[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=6B28D79E'
            if ($isGuest) {
                "[Primers] original $identity order=LLS"
                '[Disconnect] Sent personal pistol index=1 seed=-771'
                '[Disconnect] PASS drawn tether mode=1 index=25'
                "[Primers] offline $identity order=SLL"
                '[Disconnect] PASS removed guest pistol assembly.'
                "[Primers] PASS retained $identity order=SLL"
            } else {
                '[Disconnect] Restored personal M1911A1 seed=-771 chamber=3029506943 rounds=3 mounts=1'
                "[Primers] PASS dropped $identity order=LLS"
                '[Disconnect] PASS retained avatar and released physical belt item at 30 seconds.'
            }
            '[Info   :Multiplayer by LionManOfGod] PASS campaign layout agreement and facility tracking'
            '[Info   :Multiplayer by LionManOfGod] PASS Hub capture with independent desktop peer'
        )
        if ($isGuest) {
            switch ($Fault) {
                'peer' { $event[0] = $event[0].Replace("$pairId","$wrongId") }
                'root' { $event[0] = $event[0].Replace($root,"$fixture/other/PairGuest") }
                'layout' { $event[1] = $event[1].Replace('6B28D79E','6B28D79F') }
                'original' { $event[2] = $event[2].Replace('LLS','LSL') }
                'zero' { $event[2] = $event[2].Replace('214','0') }
                'sent' { $event[3] = $event[3].Replace('-771','77') }
                'wrongHand' { $event[4] = $event[4].Replace('25','24') }
                'offline' { $event[5] = $event[5].Replace('SLL','LLS') }
                'wrongMag' { $event[7] = $event[7].Replace('214','215') }
                'survivor' { $event[7] = $event[7].Replace('SLL','LLS') }
                'lateDraw' { $event[4],$event[5] = $event[5],$event[4] }
                'earlySend' { $event[2],$event[3] = $event[3],$event[2] }
                'extraSend' { $event += $event[3].Replace('-771','-772') }
                'early' { $event[6],$event[7] = $event[7],$event[6] }
                'late' { $event[5],$event[6] = $event[6],$event[5] }
                'reordered' { $event[2],$event[5] = $event[5],$event[2] }
                'exception' { $summary[1] = 'exceptions: 1 (1 distinct)' }
                'error' { $event += '[Error  :Multiplayer by LionManOfGod] test failure' }
            }
        } else {
            switch ($Fault) {
                'seed' { $event[1] = $event[1].Replace('-2000510018','-2000510017') }
                'rounds' { $event[2] = $event[2].Replace('rounds=3','rounds=2') }
                'empty' { $event[2] = $event[2].Replace('3029506943','0') }
                'wrongGun' { $event[3] = $event[3].Replace('-771','-773') }
                'wrongDropMag' { $event[3] = $event[3].Replace('214','215') }
                'drop' { $event[3] = $event[3].Replace('LLS','SLL') }
                'earlyDrop' { $event[2],$event[3] = $event[3],$event[2] }
                'lateDrop' { $event[3],$event[4] = $event[4],$event[3] }
                'extraDrop' { $event += $event[2].Replace('-771','-772') }
                'summary' { $summary[0] = "$path.stale" }
                'crash' { $summary[2] = 'crash' }
                'cleanup' { $event += "Can't add component to object that is being destroyed." }
                'declined' { $event += '[Disconnect] Declined gear drop. synthetic failure' }
            }
        }
        if ($Fault -cmatch "^(omit|repeat)$role(\d+)$") {
            $i = [int]$Matches[2]
            if ($Matches[1] -ceq 'omit') { $event[$i] = 'omitted' } else { $event += $event[$i] }
        }
        if ($Foreign -or $Fault -eq 'unexpectedMove') {
            $probe = "[Cartridge] PASS preflight $identity original=LS replacement=LSLL controls=ok"
            $commit = "[Cartridge] PASS consumed $identity moved=1 replacement=SLL retry=unchanged"
            if ($isGuest) {
                $event = @($event[0..5]) + $probe + $event[6] + $commit + @($event[7..9])
                switch ($Fault) {
                    'wrongTokenSeed' { $event[6] = $probe.Replace('-771','-772') }
                    'wrongSurvivorSeed' { $event[8] = $commit.Replace('214','215') }
                    'badSuffix' { $event[6] = $probe.Replace('LSLL','LLSL') }
                    'badOriginal' { $event[6] = $probe.Replace('original=LS','original=SL') }
                    'badControls' { $event[6] = $probe.Replace('ok','failed') }
                    'changedOnRetry' { $event[8] = $commit.Replace('unchanged','changed') }
                    'extraRound' { $event[8] = $commit.Replace('SLL','LSLL') }
                    'twice' { $event[8] = $commit.Replace('moved=1','moved=2') }
                    'noProbe' { $event[6] = 'omitted' }
                    'noCommit' { $event[8] = 'omitted' }
                    'duplicateProbe' { $event += $probe }
                    'duplicateCommit' { $event += $commit }
                    'beforeSwap' { $event[5],$event[6] = $event[6],$event[5] }
                    'afterClear' { $event[6],$event[7] = $event[7],$event[6] }
                    'beforeClear' { $event[7],$event[8] = $event[8],$event[7] }
                    'afterRetained' { $event[8],$event[9] = $event[9],$event[8] }
                }
                $applied = '[Gear] Cartridge applied seq=10 first=7 last=12'
                switch ($Fault) {
                    'wrapReceipt' { $applied = '[Gear] Cartridge applied seq=0 first=4294967294 last=1' }
                    'missingReceipt' { $applied = 'omitted' }
                    'staleReceipt' { $applied = $applied.Replace('seq=10','seq=6') }
                    'futureReceipt' { $applied = $applied.Replace('seq=10','seq=13') }
                    'reversedReceipt' { $applied = $applied.Replace('first=7','first=14') }
                    'oversizeReceipt' { $applied = $applied.Replace('seq=10','seq=4294967296') }
                    'repeatReceipt' { $event += $applied }
                }
                $event = @($event[0..7]) + $applied + @($event[8..($event.Count-1)])
                if ($Fault -eq 'lateReceipt') { $event[8],$event[9] = $event[9],$event[8] }
                if ($Fault -eq 'earlyReceipt') { $event[7],$event[8] = $event[8],$event[7] }
            } elseif ($Fault -eq 'wrongRole') { $event += $commit }
        }
        if ($Retry -or $Fault -eq 'unexpectedRetry') {
            $pending = '[CartridgeRetry] pending anchor=81 seq=10 token=9'
            $cleared = '[CartridgeRetry] cleared anchor=81 seq=10 token=9'
            $resolved = '[CartridgeRetry] PASS resolved seq=10 token=9'
            if ($isGuest) {
                $event = @($event[0..6]) + $pending + $event[7] + $cleared + $resolved + @($event[8..($event.Count-1)])
                switch ($Fault) {
                    'changedAnchor' { $event[9] = $cleared.Replace('81','82') }
                    'changedToken' { $event[10] = $resolved.Replace('token=9','token=8') }
                    'changedSeq' { $event[7] = $pending.Replace('seq=10','seq=9') }
                    'badAnchor' { $event[7] = $pending.Replace('81','4294967296') }
                    'noRetry' { $event[9] = 'omitted' }
                    'repeatedRetry' { $event += $cleared }
                    'latePending' { $event[7],$event[8] = $event[8],$event[7] }
                    'earlyRetry' { $event[8],$event[9] = $event[9],$event[8] }
                    'lateResolved' { $event[10],$event[11] = $event[11],$event[10] }
                }
            } elseif ($Fault -eq 'hostRetry') { $event += $pending }
        }
        if ($Physical -or $Fault -eq 'unexpectedPhysical') {
            $probe = "[LooseReconnect] PASS preflight $identity original=LS wrappers=2 replacement=SLL"
            $commit = "[LooseReconnect] PASS consumed $identity moved=1 twin=untouched replacement=SLL"
            $applied = '[Gear] Cartridge applied seq=10 first=7 last=12'
            if ($isGuest) {
                $event = @($event[0..5]) + $probe + $event[6] + $applied + $commit + @($event[7..9])
                switch ($Fault) {
                    'noPhysical' { $event[6] = 'omitted' }
                    'wrongPhysical' { $event[9] = $commit.Replace('-771','-772') }
                    'noTwin' { $event[6] = $probe.Replace('wrappers=2','wrappers=1') }
                    'lostTwin' { $event[9] = $commit.Replace('untouched','lost') }
                    'wrongTail' { $event[6] = $probe.Replace('original=LS','original=SL') }
                    'changedSpare' { $event[9] = $commit.Replace('SLL','LLS') }
                    'duplicatePhysical' { $event += $commit }
                    'earlyPhysical' { $event[6],$event[7] = $event[7],$event[6] }
                    'stalePhysical' { $event[8] = $applied.Replace('seq=10','seq=6') }
                    'latePhysical' { $event[8],$event[9] = $event[9],$event[8] }
                }
            } elseif ($Fault -eq 'hostPhysical') { $event += $commit }
        }
        if ($Loose) {
            $spent = "[Spent] PASS roundtrip $identity chamber=spent order=LLS shots=0 original=live"
            $transfer = "[Loose] PASS copy $identity spent=ejected live=mag-breech-chamber-loose tail=LS wrappers=2 active=0 shots=0"
            if ($isGuest) {
                $event = @($event[0..1]) + $spent + $transfer + @($event[2..($event.Count-1)])
                switch ($Fault) {
                    'noSpent' { $event[2] = 'omitted' }
                    'noLoose' { $event[3] = 'omitted' }
                    'twoLoose' { $event += $transfer }
                    'earlyLoose' { $event[2],$event[3] = $event[3],$event[2] }
                    'lateLoose' { $event[3],$event[4] = $event[4],$event[3] }
                    'wrongLooseGun' { $event[3] = $transfer.Replace('-771','-770') }
                    'wrongLooseMag' { $event[3] = $transfer.Replace('214','215') }
                    'badLooseTail' { $event[3] = $transfer.Replace('tail=LS','tail=SL') }
                    'noBreech' { $event[3] = $transfer.Replace('mag-breech','mag') }
                    'oneLoose' { $event[3] = $transfer.Replace('wrappers=2','wrappers=1') }
                    'leakLoose' { $event[3] = $transfer.Replace('active=0','active=1') }
                    'shotLoose' { $event[3] = $transfer.Replace('shots=0','shots=1') }
                }
            } elseif ($Fault -eq 'hostLoose') { $event += $transfer }
        }
        Set-Content -LiteralPath $path -Value $event
        Set-Content -LiteralPath "$path.summary.txt" -Value $summary
    }
    try {
        $output = @(& "$fixture/tests/CheckPrimerSwap.ps1" -ReplayLogs $files -ForeignMagazine:$Foreign -RetryCartridge:$Retry -RequireLoose:$Loose -LooseReconnect:$Physical 6>&1 | ForEach-Object { "$_" })
    } catch {
        if (!$Expected -or $_.Exception.Message -cne $Expected) { throw }
        $script:rejected++
        return
    }
    if ($Expected) { throw "Primer replay accepted $Fault." }
    if (@($output -ceq "PASS original LLS on host, replacement SLL on guest, $identity profile=$pairId").Count -ne 1) {
        throw 'Missing paired replay success marker.'
    }
    if ($Foreign -and @($output -ceq "PASS transferred live cartridge removed once, $identity profile=$pairId").Count -ne 1) {
        throw 'Missing cartridge proof.'
    }
    if ($Retry -and @($output -ceq 'PASS same-anchor cartridge retry anchor=81 seq=10 token=9').Count -ne 1) {
        throw 'Missing retry proof.'
    }
    if (@($output -ceq "PASS disposable M1911 chamber and loose cartridge identity, $identity profile=$pairId").Count -ne [int]$Loose.IsPresent) {
        throw 'Missing or unexpected disposable cartridge proof.'
    }
    if (@($output -ceq "PASS loose original removed and identical control retained, $identity profile=$pairId").Count -ne [int]$Physical.IsPresent) {
        throw 'Missing or unexpected loose reconnect proof.'
    }
    $script:accepted++
}

try {
    $null = [IO.Directory]::CreateDirectory("$fixture/tests")
    Copy-Item -LiteralPath $Verifier -Destination "$fixture/tests/CheckPrimerSwap.ps1"
    "function Get-SoloRoots { throw 'Unexpected live launcher path.' }" |
        Set-Content -LiteralPath "$fixture/tests/SoloGuard.ps1"
    Test-PrimerReplay
    Test-PrimerReplay 'peer' 'Mismatched primer pair.'
    foreach ($fault in 'root','error','exception') { Test-PrimerReplay $fault $badGuest }
    foreach ($fault in 'summary','crash','cleanup','declined') { Test-PrimerReplay $fault $badHost }
    foreach ($fault in 'seed','layout') { Test-PrimerReplay $fault $badLayout }
    foreach ($fault in 'original','zero','reordered') { Test-PrimerReplay $fault $badShape }
    foreach ($fault in 'sent','wrongHand','offline','wrongMag','survivor','early','late',
        'lateDraw','earlySend','extraSend','earlyDrop','lateDrop','extraDrop',
        'rounds','empty','wrongGun','wrongDropMag','drop') { Test-PrimerReplay $fault $badTransfer }
    foreach ($role in 'Host','Guest') {
        $expect = if ($role -eq 'Host') {
            $badHost,$badLayout,$badTransfer,$badShape,$badTransfer,$badHost,$badHost
        } else {
            $badGuest,$badLayout,$badShape,$badTransfer,$badTransfer,$badShape,$badTransfer,$badShape,$badGuest,$badGuest
        }
        for ($i=0; $i -lt $expect.Count; $i++) {
            Test-PrimerReplay "omit$role$i" $expect[$i]
            Test-PrimerReplay "repeat$role$i" $expect[$i]
        }
    }
    Test-PrimerReplay -Foreign
    Test-PrimerReplay 'wrapReceipt' -Foreign
    foreach ($fault in 'missingReceipt','staleReceipt','futureReceipt','reversedReceipt',
        'oversizeReceipt','repeatReceipt','lateReceipt','earlyReceipt') {
        Test-PrimerReplay $fault 'Invalid cartridge receipt sequence.' -Foreign
    }
    Test-PrimerReplay 'unexpectedMove' 'Unexpected cartridge evidence.'
    Test-PrimerReplay 'wrongRole' 'Unexpected cartridge evidence.' -Foreign
    foreach ($fault in 'wrongTokenSeed','wrongSurvivorSeed','badSuffix','badOriginal','badControls',
        'changedOnRetry','extraRound','twice','noProbe','noCommit','duplicateProbe','duplicateCommit',
        'beforeSwap','afterClear','beforeClear','afterRetained') {
        Test-PrimerReplay $fault 'Invalid foreign cartridge evidence.' -Foreign
    }
    Test-PrimerReplay -Foreign -Retry
    Test-PrimerReplay 'unexpectedRetry' 'Unexpected cartridge retry evidence.' -Foreign
    Test-PrimerReplay 'hostRetry' 'Unexpected cartridge retry evidence.' -Foreign -Retry
    foreach ($fault in 'changedAnchor','changedToken','changedSeq','badAnchor','noRetry',
        'repeatedRetry','latePending','earlyRetry','lateResolved') {
        Test-PrimerReplay $fault 'Invalid same-anchor cartridge retry.' -Foreign -Retry
    }
    Test-PrimerReplay -Loose
    Test-PrimerReplay -Loose -Foreign -Retry
    foreach ($fault in 'noSpent','noLoose','twoLoose','earlyLoose','lateLoose','wrongLooseGun',
        'wrongLooseMag','badLooseTail','noBreech','oneLoose','leakLoose','shotLoose','hostLoose') {
        Test-PrimerReplay $fault 'Invalid loose cartridge proof.' -Loose
    }
    Test-PrimerReplay -Physical -Loose
    Test-PrimerReplay 'noCopy' 'Invalid loose cartridge proof.' -Physical
    Test-PrimerReplay 'unexpectedPhysical' 'Unexpected loose reconnect evidence.' -Loose
    Test-PrimerReplay 'hostPhysical' 'Unexpected loose reconnect evidence.' -Physical -Loose
    foreach ($fault in 'noPhysical','wrongPhysical','noTwin','lostTwin','wrongTail','changedSpare',
        'duplicatePhysical','earlyPhysical') {
        Test-PrimerReplay $fault 'Invalid loose reconnect evidence.' -Physical -Loose
    }
    foreach ($fault in 'stalePhysical','latePhysical') {
        Test-PrimerReplay $fault 'Invalid cartridge receipt sequence.' -Physical -Loose
    }
    Write-Host "PASS primer replay valid=$accepted rejected=$rejected"
} finally {
    $target = Get-Item -LiteralPath $fixture
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
