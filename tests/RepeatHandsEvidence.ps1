# Exercise only the archival path. The temporary project contains no launcher.
$ErrorActionPreference = 'Stop'
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$root = Join-Path $temp ('RetubedHands-' + [guid]::NewGuid().ToString('N'))
$info = '[Info   :Multiplayer by LionManOfGod] [Rejoin]'
$pistol = 'pistol token=8 content=213773794 seed=-381 chamber=3029506943 fired=False magazine=20441765 magSeed=29 rounds=3 live=3 mount=13114382 mountSeed=76'
$retired = '[Rejoin] PASS same-frame pickup retired one loose coin.'

function Test-HandsArchive([string]$case, [string]$failure, [switch]$Shuffle,[string]$Infected) {
    $archive = Join-Path $root "$case-$Infected"
    $scripts = New-Item -ItemType Directory -Path "$archive/tests" -Force
    $verify = Join-Path $scripts.FullName 'RepeatHands.ps1'
    Copy-Item -LiteralPath "$PSScriptRoot/RepeatHands.ps1" -Destination $verify
    if ($Infected) { Copy-Item -LiteralPath "$PSScriptRoot/InfectedStarter.ps1" -Destination $scripts.FullName }
    $profiles = @([guid]::NewGuid(), [guid]::NewGuid(), [guid]::NewGuid())
    $options = @{}
    if ($Infected) { $options.InfectedStarter = $Infected }
    if ($Shuffle) {
        $options.CompletedProfile = [guid]::NewGuid()
        $route = '[Campaign] Applying host route 1073741827'
        $order = '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
        $lab = "$archive/build/lab"
        $history = '[{"depthLevel":5,"died":false,"score":4505}]'
        if ($case -eq 'unfinished') { $history = '[{"depthLevel":4,"died":false}]' }
        if ($case -eq 'died') { $history = '[{"depthLevel":5,"died":true}]' }
        if ($case -eq 'multiple') { $history = '[{"depthLevel":5,"died":false},{"depthLevel":5,"died":false}]' }
        foreach ($id in $options.CompletedProfile,$profiles[0]) {
            if (($case -eq 'missingSource' -and $id -eq $options.CompletedProfile) -or
                ($case -eq 'missingHost' -and $id -eq $profiles[0])) { continue }
            $slot = New-Item -ItemType Directory -Path "$lab/PairHost/profiles/$id/coop/slot-1" -Force
            $record = if ($case -eq 'different' -and $id -eq $profiles[0]) { $history.Replace('4505','4506') } else { $history }
            Set-Content -LiteralPath "$($slot.FullName)/run-history.json" -Value $record
        }
        foreach ($id in $profiles) {
            if ($case -eq 'missingGuest' -and $id -eq $profiles[1]) { continue }
            $null = New-Item -ItemType Directory -Path "$lab/PairGuest/profiles/$id/coop/slot-1" -Force
        }
        if ($case -eq 'history') {
            Set-Content -LiteralPath "$lab/PairGuest/profiles/$($profiles[2])/coop/slot-1/run-history.json" -Value $history
        }
    }
    $identity = [guid]::NewGuid()
    for ($guest=0; $guest -le 2; $guest++) {
        if ($guest -eq 1 -and $case -in 'missingGuest','missingIdentity') { continue }
        $coop = [IO.Directory]::CreateDirectory("$archive/build/lab/PairGuest/profiles/$($profiles[$guest])/coop").FullName
        $bytes = $identity.ToByteArray()
        if (($guest -eq 1 -and $case -eq 'otherFirst') -or ($guest -eq 2 -and $case -eq 'otherSecond')) {
            $bytes = [guid]::NewGuid().ToByteArray()
        }
        if ($guest -eq 0 -and $case -eq 'shortIdentity') { $bytes = [byte[]](1,2,3) }
        if ($guest -eq 2 -and $case -eq 'emptyIdentity') { $bytes = [guid]::Empty.ToByteArray() }
        [IO.File]::WriteAllBytes("$coop/player.id",$bytes)
    }
    $since = (Get-Date).AddMinutes(-1)
    # Write the host first and close it last. Actual file creation order works
    # on filesystems that do not support setting creation times.
    for ($i=0; $i -le 3; $i++) {
        $role = if ($i -eq 0) { 'Host' } else { 'Guest' }
        $folder = New-Item -ItemType Directory -Path "$archive/build/lab/Pair$role/logs" -Force
        $file = Join-Path $folder.FullName "player_20260101_12000$i.log"
        $profile = $profiles[[Math]::Max(0,$i-1)]
        if ($case -eq 'mixed' -and $i -eq 1) { $profile = [guid]::NewGuid() }
        if ($case -eq 'reused' -and $i -eq 3) { $profile = $profiles[1] }
        $phase = if ($i -ge 2) { 'Rejoin' } else { 'Hub' }
        $flag = if ($role -eq $Infected) { 2 } else { 1 }
        $eligible = $Infected -eq 'Guest'
        $effective = if ($eligible) { 1 } else { 2 }
        if ($case -eq 'sameLocal' -and $i -eq 2) { $flag = 1 }
        $profileRoot = [IO.Path]::GetFullPath("$archive/build/lab/Pair$role/profiles/$profile")
        if ($i -eq 2 -and $case -eq 'otherRoot') { $profileRoot = $profileRoot.Replace('lab','archive') }
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $profileRoot"
            if ($Shuffle) {
                if ($case -eq 'version' -and $i -eq 2) { '[Info   :BepInEx] Loading [Facility Shuffle 1.11.0]' }
                else { '[Info   :BepInEx] Loading [Facility Shuffle 1.16.0]' }
                if ($case -eq 'pluginError' -and !$i) { '[Error  :Facility Shuffle] Failed to select route.' }
            }
            if ($i -ge 2) {
                "$info Shortened four startup waits for the replacement guest."
                '[Loading] Waiting for Platform'
                '[Loading] Loading content'
                '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Hub'
            }
            if ($Shuffle) {
                if (!$i -and $case -ne 'noOrders') { '[Orders] Restored host work orders.' }
                if ($Infected -and !($i -eq 3 -and $case -eq 'noReader')) { "[Starter] $phase role=$role local=$flag" }
                if (!$i -and $case -eq 'hostRoute') { $route }
                if ($i -eq 1 -and $case -eq 'wrongRoute') { '[Campaign] Applying host route 3' }
                elseif ($i -gt 0 -and !($i -eq 3 -and $case -eq 'lateRoute')) { $route }
                '[Info   :Facility Shuffle] Seed -2000510018: Infected Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge'
                if ($case -eq 'wrongOrder' -and $i -eq 2) { '[Campaign] Facility Shuffle order=0,1,2,3,4,5' }
                else { $order }
                if ($i -eq 3 -and $case -eq 'lateRoute') { $route }
            }
            if ($Shuffle -and $case -ne 'vanilla') {
                if ($Infected) {
                    '[Facility] Beginning level generation of extref://footlong.base/FacilityLevel/FLevel_Bunker1_InfectedReach and seed 1662047190. Weather is extref:///'
                    "[Starter] Layout role=$role local=$flag eligible=$eligible effective=$effective"
                    $placement = 'rooms=0 locks=0 position=none'
                    if ($eligible) {
                        if ($case -ne 'noNative' -or $i -ne 1) { 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat' }
                        $position = if ($case -eq 'wrongPlacement' -and $i -eq 2) { '1,2,3,1' } else { '-2,5,0,0' }
                        $placement = "rooms=1 locks=1 position=$position"
                    }
                    "[Starter] Generated role=$role local=$flag $placement"
                }
                $layout = if ($case -eq 'diverged' -and $i -eq 3) { 'ABCDEF12' } else { '1C39998C' }
                "[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FacilityLevel/FLevel_Bunker1_InfectedReach rooms=18 layout=$layout"
            } else {
                '[Campaign] Generated seed=-2000510018 level=UpperReach rooms=24 layout=6B28D79E'
            }
            if (($i -gt 0 -and !($i -eq 3 -and $case -in 'noTicket','lateTicket')) -or
                (!$i -and $case -eq 'hostTicket')) { "$info Saved guest return ticket." }
            if ($i -eq 2 -and $case -eq 'doubleTicket') { '[Rejoin] Saved guest return ticket.' }
            if ($i -eq 0) {
                "$info fresh process gapMs=25432 routes=1"
                if ($case -ne 'held') { "$info PASS four loose pickups confirmed after restart." }
                $gap = if ($case -eq 'expired') { 30000 } else { 26940 }
                "$info fresh process gapMs=$gap routes=2"
                if ($case -eq 'dropped') { '[Disconnect] Restored personal Squoin_1 seed=-100' }
            } elseif ($i -eq 1) {
                "[Rejoin] original $pistol"
                foreach ($seed in -100,101,102,103) { "[Stack] Squoin_1 seed=$seed offline=False simple=True" }
                "$info PASS quitting original guest."
            } else {
                "$info Restored guest position and health."
                if ($i -eq 3 -and $case -eq 'lateTicket') { "$info Saved guest return ticket." }
                foreach ($seed in -100,101,102,103) {
                    $token = [Math]::Abs($seed)-90
                    if ($i -eq 3 -and $seed -eq 103) {
                        if ($case -eq 'missing') { continue }
                        if ($case -eq 'changed') { $token = 19 }
                        if ($case -eq 'duplicate') { $token = 11 }
                        if ($case -eq 'pistol') { $token = 8 }
                    }
                    "[Rejoin] Hand pickup seed=$seed token=$token"
                }
                "[Rejoin] PASS retained $pistol"
                $count = if ($case -eq 'count' -and $i -eq 3) { 11 } else { 12 }
                if ($i -eq 3 -and $case -eq 'premature') { $retired }
                "[Rejoin] PASS restored $count private items with populated belt, rig, pack and headwear."
                if ($case -eq 'stale' -or ($i -eq 3 -and $case -notin 'premature','late','absent')) { $retired }
                "$info PASS preserved guest damage and retained equipment."
                if ($i -eq 3 -and $case -eq 'late') { $retired }
            }
            if ($i -ne 1) { "$info PASS live facility tracking resumed." }
        )
        Set-Content -LiteralPath $file -Value $lines
        if (!$i) { $server = $file }
        else {
            Add-Content -LiteralPath $file -Value '[PortTest] gap coverage final: fixture'
            $path = if ($case -eq 'otherSummary' -and $i -eq 2) { $file.Replace('PairGuest','PairHost') } else { $file }
            Set-Content -LiteralPath "$file.summary.txt" -Value @($path,'exceptions: 0 (0 distinct)','no crash')
        }
        Start-Sleep -Milliseconds 25
    }
    Add-Content -LiteralPath $server -Value '[PortTest] gap coverage final: fixture'
    Set-Content -LiteralPath "$server.summary.txt" -Value @($server,'exceptions: 0 (0 distinct)','no crash')
    if ($case -eq 'lateHost') { [IO.File]::SetLastWriteTimeUtc("$server.summary.txt",[datetime]::UtcNow.AddMinutes(-1)) }
    if ($case -eq 'lateGuest') { [IO.File]::SetLastWriteTimeUtc("$file.summary.txt",[datetime]::UtcNow.AddMinutes(-1)) }
    try {
        $result = & $verify -VerifySince $since -VerifyUntil (Get-Date).AddMinutes(1) @options 6>&1
    } catch {
        if (!$failure -or !$_.Exception.Message.StartsWith($failure)) { throw }
        return
    }
    if ($failure) { throw "Verifier accepted invalid archive $case." }
    if ($Infected -and "$result" -notmatch "PASS Infected Starter rescued=$Infected ") { throw 'Missing Infected Starter proof.' }
    if ("$result" -notmatch 'PASS four loose coins and loaded pistol survived two fresh guests after 25432 and 26940 ms') {
        throw 'Missing success proof from the synthetic archive.'
    }
}

New-Item -ItemType Directory -Path $root | Out-Null
try {
    Test-HandsArchive valid
    Test-HandsArchive otherRoot 'Unexpected Guest profile root'
    foreach ($case in 'lateHost','lateGuest','otherSummary') { Test-HandsArchive $case 'Unclean shutdown' }
    foreach ($case in 'missingIdentity','shortIdentity') { Test-HandsArchive $case 'Missing or malformed hand restart identity.' }
    foreach ($case in 'emptyIdentity','otherFirst','otherSecond') { Test-HandsArchive $case 'Changed hand restart identity.' }
    foreach ($case in 'noTicket','hostTicket','doubleTicket') { Test-HandsArchive $case 'Missing unique return ticket' }
    Test-HandsArchive lateTicket 'Missing, repeated or out-of-order proof'
    Test-HandsArchive otherSecond 'Changed hand restart identity.' -Shuffle -Infected Guest
    Test-HandsArchive mixed 'Expected one continuous host'
    Test-HandsArchive reused 'Expected one continuous host'
    foreach ($case in 'changed','duplicate','pistol') {
        Test-HandsArchive $case 'Hand pickup duplicated or changed identity.'
    }
    Test-HandsArchive missing 'Missing restored hand pickups.'
    Test-HandsArchive count 'Missing, repeated or out-of-order proof'
    Test-HandsArchive held 'Expected two returns'
    Test-HandsArchive dropped 'Expected two returns'
    Test-HandsArchive expired 'Return 2 outside grace'
    foreach ($case in 'stale','premature','late','absent') {
        Test-HandsArchive $case 'Expected one same-frame grab'
    }
    Test-HandsArchive shuffled -Shuffle
    foreach ($case in 'history','version','pluginError','hostRoute','wrongRoute','lateRoute','wrongOrder','vanilla',
        'different','unfinished','died','multiple','noOrders','missingGuest','missingSource','missingHost') {
        Test-HandsArchive $case 'Unverified host Shuffle route' -Shuffle
    }
    Test-HandsArchive diverged 'Restart changed the facility layout.' -Shuffle
    Test-HandsArchive infectedGuest -Shuffle -Infected Guest
    Test-HandsArchive infectedHost -Shuffle -Infected Host
    foreach ($case in 'sameLocal','noReader','noNative','wrongPlacement') {
        Test-HandsArchive $case 'Invalid Infected Starter' -Shuffle -Infected Guest
    }
    Test-HandsArchive expired 'Return 2 outside grace' -Shuffle -Infected Guest
    Test-HandsArchive changed 'Hand pickup duplicated or changed identity.' -Shuffle -Infected Guest
    Write-Host 'PASS hand restart archives, Shuffle, opposite Starter Meat flags and failure cases.'
} finally {
    $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
    if ($resolved -ne [IO.Path]::GetFullPath($root) -or
        (Split-Path -Leaf $resolved) -notmatch '^RetubedHands-[0-9a-f]{32}$') {
        throw 'Unexpected temporary archive path.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
