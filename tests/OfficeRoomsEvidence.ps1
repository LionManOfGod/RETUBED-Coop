# Run the wrapper in a disposable install with no game, user files or native plugin.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'office-evidence-' + [guid]::NewGuid().ToString('N')
$fixtureRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$keep = @{}
$settings = 'RETUBED_ROOT','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB',
    'RETUBED_COOP_TRIAL_RESCUE_ROOM','RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_OFFICE_ROOM','RETUBED_COOP_TRIAL_OFFICE_RELEASE'
foreach ($key in $settings) { $keep[$key] = [Environment]::GetEnvironmentVariable($key) }
$seen = [Collections.Generic.HashSet[guid]]::new()

function Write-OfficeFixture([guid]$Fresh,[string]$Direction) {
    if (!$seen.Add($Fresh) -or $Fresh -eq [guid]::Empty) { throw 'Reused Offices profile.' }
    $steps.Add($Direction)
    $capture.Id = $Fresh
    $level = 'extref://footlong.base/FLevel_Bunker2_Offices'
    $levelSeed = if ($expectedSeed -eq 313006320) { 1135325750 } else { 2063655034 }
    $hash = $hashes[$Direction]
    if ($problem -eq 'identical' -and $Direction -eq 'pocket') { $hash = $hashes.fashion }
    $fashion = $Direction -in 'both','fashion'
    $pocket = $Direction -in 'both','pocket'
    $a = 2 - [int]$fashion
    $b = 2 - [int]$pocket
    $absent = 'rooms=0 locks=0 position=none'
    $firstRoom = if ($fashion) { 'rooms=1 locks=2 position=-4,3,0,2' } else { $absent }
    $secondRoom = if ($pocket) { 'rooms=1 locks=1 position=2,6,-1,0' } else { $absent }
    foreach ($side in 'Host','Guest') {
        $folder = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/profiles/$Fresh").FullName
        if ($targetName) {
            $suffix = if ($targetName -eq 'Fashion') { '2_Fashion' } else { '1_Pocket' }
            $native = @{}
            if (($side -eq 'Host' -and $problem -ne 'nativeMissing') -or ($side -eq 'Guest' -and $problem -eq 'nativeLeak')) {
                $native["extref://footlong.base/FacilityFlag/FoundMerchant_$($suffix)Meat"] = 2
            }
            $dataFolder = [IO.Directory]::CreateDirectory("$folder/SaveData/Profile0/footlong.base").FullName
            $nativeZip = [IO.Compression.GZipStream]::new([IO.File]::Create("$dataFolder/Flags.json.gz"),[IO.Compression.CompressionMode]::Compress)
            $nativeWriter = [IO.StreamWriter]::new($nativeZip)
            try { $nativeWriter.Write((@{Version=0; Data=@{Flags=$native}} | ConvertTo-Json -Depth 5 -Compress)) }
            finally { $nativeWriter.Dispose() }
        }
        $logs = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/logs").FullName
        $stamp = [datetime]::new(2026,12,22,0,0,0,[DateTimeKind]::Utc).AddSeconds($seen.Count)
        $path = Join-Path $logs ('player_' + $stamp.ToString('yyyyMMdd_HHmmss',[cultureinfo]::InvariantCulture) + '.log')
        $f = if ($side -eq 'Host') { $a } else { 3-$a }
        $p = if ($side -eq 'Host') { $b } else { 3-$b }
        if ($targetName) { $f = $p = 1 }
        $lines = @(
            '[Info   :   BepInEx] Loading [Facility Shuffle 1.13.0]'
            '[Info   :Facility Shuffle] Facility Shuffle ready.'
            "[Recomp] user data folder (-recomp-userdata): $folder"
            "[Office] Hub role=$side fashion=$f pocket=$p"
            if ($side -eq 'Guest') { '[Campaign] Applying host route 1073741825' }
            "[Info   :Facility Shuffle] Seed $($expectedSeed): Offices -> Upper Reach -> Stilts -> Warehouses -> Habs -> Bridge"
            '[Campaign] Facility Shuffle order=1,0,4,2,3,5'
            "[Facility] Beginning level generation of $level and seed $levelSeed. Weather is extref:///"
            "[Office] Layout role=$side merchant=Fashion local=$f eligible=$fashion effective=$a"
            "[Office] Layout role=$side merchant=Pocket local=$p eligible=$pocket effective=$b"
            if ($fashion) { 'Room profile: extref://footlong.base/Room_Bunker_NPC_FashionMeat' }
            if ($pocket) { 'Room profile: extref://footlong.base/Room_Bunker_NPC_PocketMeat' }
            "[Office] Generated role=$side merchant=Fashion local=$f $firstRoom"
            "[Office] Generated role=$side merchant=Pocket local=$p $secondRoom"
            "[Campaign] Generated seed=$expectedSeed level=$level rooms=24 layout=$hash"
        )
        if ($targetName) {
            $other = if ($targetName -ceq 'Fashion') { 'Pocket' } else { 'Fashion' }
            $bits = @{Fashion=8;Pocket=4}
            $detail = "role=$side target=$targetName bit=$($bits[$targetName]) door=12 other=$other bit=$($bits[$other]) door=31 locked=True trapped=True confirmed=False local=1"
            $events = @(
                '[Campaign] PASS locked press rejected and unlocked door=7'
                "[OfficeRelease] Ready $detail"
                '[CardTrial] Trying SecCard_L0 on SecLock_L0'
                '[CardTrial] reader=2 target=(1, 2, 3) pickup=(2, 3, 4) min=(3, 4, 5) max=(4, 5, 6)'
                '[Release] Ready door=12 reader=2 local=1'
            )
            if ($side -ceq 'Host') {
                $events += '[CardTrial] PASS downed guest blocked with valid held card'
                $events += '[Release] Downed door=12 reader=2 card=39 locked=True local=1'
                $final = 2
                $keys = @{
                    Fashion='extref://footlong.base/FacilityFlag/FoundMerchant_2_FashionMeat'
                    Pocket='extref://footlong.base/FacilityFlag/FoundMerchant_1_PocketMeat'
                }
                $flags = @{}
                $flags[$keys[$targetName]] = 2
                if ($expectedSeed -eq 313006320) { $flags[$keys[$other]] = 1 }
                switch ($problem) {
                    'wrongFlag' { $flags[$keys[$targetName]] = 1 }
                    'stringFlag' { $flags[$keys[$targetName]] = '2' }
                    'alsoFreed' { $flags[$keys[$other]] = 2 }
                    'stringOther' { $flags[$keys[$other]] = '1' }
                    'onlyOther' { $flags.Remove($keys[$targetName]); $flags[$keys[$other]] = 2 }
                    'wrongCase' { $flags.Remove($keys[$targetName]); $flags[$keys[$targetName].ToUpperInvariant()] = 2 }
                    'downedId' { $events[-1] = $events[-1].Replace('card=39','card=40') }
                }
                if ($problem -ne 'noCheckpoint') {
                    $slot = [IO.Directory]::CreateDirectory("$folder/coop/slot-1").FullName
                    $gzip = [IO.Compression.GZipStream]::new([IO.File]::Create("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Compress)
                    $writer = [IO.StreamWriter]::new($gzip)
                    $data = @{CoopFlags=$flags; ObjectiveProgress=@{}; RunningWorkOrdersRefs=@()
                        TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@()}
                    if ($problem -eq 'pending') { $data.CoopReceipts = @('unexpected') }
                    if ($problem -eq 'extraMerchant') { $data.CoopFlags['extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'] = 2 }
                    try { $writer.Write((@{Version=0;Data=$data} | ConvertTo-Json -Depth 5 -Compress)) }
                    finally { $writer.Dispose() }
                }
            } else {
                $events += '[CardTrial] Holding 39'
                $final = 1
                if ($problem -eq 'heldId') { $events[-1] = '[CardTrial] Holding 38' }
            }
            $events += @(
                '[CardTrial] PASS guest L0 keycard accepted once'
                '[Release] Accepted door=12 reader=2 card=39'
                "[Release] PASS door=12 reader=2 card=39 control=0 opens=1 local=$final"
                "[OfficeRelease] PASS $detail"
            )
            switch ($problem) {
                'sameDoor' { $events = $events -creplace 'door=31','door=12' }
                'ordinaryAlias' { $events = $events -creplace 'door=31','door=7' }
                'otherRange' { $events = $events -creplace 'door=31','door=200' }
                'doorRange' { $events = $events -creplace 'door=12','door=200' }
                'readerRange' { $events = $events -creplace 'reader=2','reader=128' }
                'overflowCard' { $events = $events -creplace '39','4294967296' }
                'zeroCard' { $events = $events -creplace '39','0' }
                'controlRange' { $events = $events -creplace 'control=0','control=256' }
                'earlyRelease' { $events += $lines[-1]; $lines = $lines[0..($lines.Count-2)] }
                'wrongMerchant' { $events = $events -creplace "target=$targetName","target=$other" }
                'wrongBit' { $events = $events -creplace 'bit=8','bit=4' }
                'wrongRole' { $events = $events -creplace 'role=Guest','role=Host' }
                'wrongDoor' { $events[-1] = $events[-1].Replace('door=12','door=13') }
                'wrongReady' { $events[1] = $events[1].Replace('door=31','door=30') }
                'wrongOther' { $events[-1] = $events[-1].Replace('local=1','local=2') }
                'alsoUnlocked' { $events[-1] = $events[-1].Replace('locked=True','locked=False') }
                'alsoLeft' { $events[-1] = $events[-1].Replace('trapped=True','trapped=False') }
                'alsoConfirmed' { $events[-1] = $events[-1].Replace('confirmed=False','confirmed=True') }
                'wrongOrder' { $events[-1],$events[-2] = $events[-2],$events[-1] }
                'extraEvent' { $events += '[OfficeRelease] unexpected' }
            }
            if ($side -ceq 'Guest') {
                switch ($problem) {
                    'peerDoor' { $events = $events -creplace 'door=12','door=13' }
                    'peerOther' { $events = $events -creplace 'door=31','door=30' }
                    'peerReader' { $events = $events -creplace 'reader=2','reader=3' }
                    'peerControl' { $events = $events -creplace 'control=0','control=-1' }
                    'peerCard' { $events = $events -creplace '39','40' }
                    'writeGuest' { $events[-2] = $events[-2].Replace('local=1','local=2') }
                    'twoOpens' { $events[-2] = $events[-2].Replace('opens=1','opens=2') }
                    'wrongAsset' { $events[2] = $events[2].Replace('SecLock_L0','SecLock_L1') }
                }
            } elseif ($problem -eq 'unchangedHost') { $events[-2] = $events[-2].Replace('local=2','local=1') }
            if ($problem -cmatch "^(omit|repeat)$side([0-9]+)$") {
                $mark = $events[[int]$Matches[2]]
                if ($Matches[1] -ceq 'omit') { $events = $events -cne $mark } else { $events += $mark }
            }
            $lines += $events
        } elseif ($problem -eq 'misplaced') { $lines += '[OfficeRelease] unexpected' }
        $report = @($path,'exceptions: 0 (0 distinct)','no crash')
        if ($problem -eq 'crossWeather' -and $Direction -eq 'none') { $lines = $lines -creplace 'Weather is .*','Weather is extref://footlong.base/FacilityWeather/FW_Chill' }
        if ($side -eq $faultRole) {
            if ($problem -eq 'noLog') { continue }
            switch -Regex ($problem) {
                '^omit(\d+)$' { $lines = @($lines -cne $lines[[int]$Matches[1]]) }
                '^repeat(\d+)$' { $lines += $lines[[int]$Matches[1]] }
                '^wrongProfileOrder$' { $lines[2],$lines[3] = $lines[3],$lines[2] }
                '^wrongHubOrder$' { $lines[3],$lines[4] = $lines[4],$lines[3] }
                '^profile$' { $lines[2] += '-stale' }
                '^plugin$' { $lines += '[Error  :Facility Shuffle] bad permutation' }
                '^version$' { $lines[0] = $lines[0].Replace('1.13.0','1.11.0') }
                '^role$' { $lines = $lines -creplace 'role=Guest','role=Host' }
                '^raw$' { $lines[-2] = $lines[-2].Replace('local=2','local=1') }
                '^route$' { $lines = $lines -creplace 'route 1073741825','route 1073741827' }
                '^level$' { $lines = $lines -creplace 'Bunker2_Offices','Bunker1_UpperReach' }
                '^seed$' { $lines = $lines -creplace "seed $levelSeed",'seed 12345' }
                '^order$' { $lines[-2],$lines[-3] = $lines[-3],$lines[-2] }
                '^eligible$' { $lines = $lines -creplace 'eligible=True','eligible=False' }
                '^effective$' { $lines = $lines -creplace 'effective=1','effective=2' }
                '^lock$' { $lines = $lines -creplace 'locks=2','locks=0' }
                '^position$' { $lines = $lines -creplace 'position=-4','position=4' }
                '^hidden$' { $lines[-2] = $lines[-2].Replace($absent,'rooms=1 locks=1 position=0,0,1,3') }
                '^overlap$' { $lines = $lines -creplace 'position=2,6,-1','position=-4,3,0' }
                '^swap$' { $lines[-6],$lines[-7] = $lines[-7],$lines[-6] }
                '^merchant$' { $lines[-2] = $lines[-2].Replace('merchant=Pocket','merchant=Fashion') }
                '^nativeLate$' { $lines[-4],$lines[-3] = $lines[-3],$lines[-4] }
                '^nativeEarly$' { $lines[-5],$lines[-6] = $lines[-6],$lines[-5] }
                '^wrongNative$' { $lines += 'Room profile: extref://footlong.base/Room_Bunker_NPC_PocketMeat' }
                '^weather$' { $lines = $lines -creplace 'Weather is .*','Weather is other' }
                '^hash$' { $lines = $lines -creplace 'layout=A494C8EC','layout=AAAABBBB' }
                '^count$' { $lines = $lines -creplace 'rooms=24','rooms=23' }
                '^foreign$' { $lines += '[Rescue] Hub role=Guest local=2' }
                '^summary$' { $report[0] += '-stale' }
                '^exception$' { $report[1] = 'exceptions: 1 (1 distinct)' }
                '^crash$' { $report[2] = 'crash' }
            }
        }
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        # All previous logs share the same write time. Choose solely by fresh path and profile.
        [IO.File]::SetLastWriteTimeUtc($path,$stamp.AddSeconds(-$seen.Count))
        if ($problem -ne 'noSummary') { [IO.File]::WriteAllLines("$path.summary.txt",[string[]]$report) }
    }
}

function Test-OfficeWrapper([string]$problem,[string]$Only,[string]$faultRole='Guest',[int]$expectedSeed=313008731,[string]$targetName) {
    $steps = [Collections.Generic.List[string]]::new()
    $options = @{}
    if ($expectedSeed -ne 313008731) { $options.Seed = $expectedSeed }
    if ($Only) { $options.Eligible = $Only }
    $branches = if ($Only) { $Only.ToLowerInvariant() } else { 'both fashion pocket none' }
    if ($targetName) { $options.Release = $targetName; $branches = 'both' }
    $reason = $null
    $capture = @{}
    $messages = [Collections.Generic.List[string]]::new()
    try { & "$fakeTests/CheckOfficeRooms.ps1" @options 6>&1 | ForEach-Object { $messages.Add([string]$_) } }
    catch {
        $reason = $_.Exception.Message
        if (!$problem -or $reason -cnotmatch '^Invalid Offices ') { throw }
    }
    $output = $messages.ToArray()
    $markers = @($output -cmatch '^\[ShopArchive\]')
    if (!$problem -and $targetName -and $expectedSeed -eq 313008731) {
        $target = $targetName.ToLowerInvariant()
        if (!$capture.Id -or $markers.Count -ne 1 -or $markers[0] -cne "[ShopArchive] $target=$($capture.Id)" -or
            $output[-1] -cne $markers[0]) { throw 'Wrong Offices archive source.' }
    } elseif ($markers.Count) { throw "Unexpected Offices archive for $problem." }
    if ($problem -and !$reason) { throw "Accepted invalid Offices $problem." }
    $expected = if ($problem -eq 'conflict') { '' } elseif ($problem -eq 'guard') { 'roots guard finally' } else { "roots guard $branches finally" }
    if (($steps -join ' ') -cne $expected) { throw "Wrong Offices guard sequence ($steps)." }
    foreach ($key in $settings[1..6]) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'inherited') { throw "Did not restore $key." }
    }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
    if (!$problem) {
        $wanted = @()
        foreach ($mode in 'Both','Fashion','Pocket','None') {
            if (!$Only -or $Only -eq $mode) { $wanted += "PASS Offices $mode seed=$expectedSeed layout=$($hashes[$mode])" }
        }
        if (!$Only) { $wanted += 'PASS four distinct Offices layouts with opposite merchant progress.' }
        if ($targetName) { $wanted = @("PASS Offices release $targetName seed=$expectedSeed layout=$($hashes.both)") }
        if ((($output -cmatch '^PASS ') -join '|') -cne ($wanted -join '|')) { throw 'Wrong Offices proof.' }
    }
}

try {
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    foreach ($key in $settings[1..6]) { [Environment]::SetEnvironmentVariable($key,'inherited') }
    $fakeProject = "$fixtureRoot/ModDev/Coop"
    $fakeTests = [IO.Directory]::CreateDirectory("$fakeProject/tests").FullName
    $fakeScripts = [IO.Directory]::CreateDirectory("$fakeProject/scripts").FullName
    $dummy = Join-Path ([IO.Directory]::CreateDirectory("$fakeProject/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](1,2,3))
    Copy-Item -LiteralPath "$PSScriptRoot/ShopProfiles.ps1" -Destination $fakeTests
    Copy-Item -LiteralPath "$PSScriptRoot/CheckOfficeRooms.ps1" -Destination $fakeTests
    Set-Content -LiteralPath "$fakeTests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $fixtureRoot) { throw 'Wrong isolated install.' }
    $steps.Add('roots')
    'save'
    'vault'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'save,vault') { throw 'Wrong guard paths.' }
    $steps.Add('guard')
    try {
        if ($problem -eq 'guard') { throw 'Invalid Offices synthetic guard failure.' }
        & $Action
        if ($problem -eq 'guardAfter') { throw 'Invalid Offices post-guard failure.' }
    } finally { $steps.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeScripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or !$FacilityShuffle -or $env:RETUBED_COOP_TRIAL_SEED -cne "$expectedSeed" -or
    $env:RETUBED_COOP_TRIAL_OFFICE_ROOM -cnotin 'both','fashion','pocket','none' -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne (2+[int][bool]$targetName) -or
    ($targetName -and ($env:RETUBED_COOP_TRIAL_OFFICE_RELEASE -cne $targetName.ToLowerInvariant() -or
        $env:RETUBED_COOP_TRIAL_OFFICE_ROOM -cne 'both')) -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) {
    throw 'Wrong Offices launcher settings.'
}
Write-OfficeFixture $Session $env:RETUBED_COOP_TRIAL_OFFICE_ROOM
'@
    $hashes = @{ both='A494C8EC'; fashion='FC44E6A1'; pocket='6167CD6E'; none='0C599BAF' }
    Test-OfficeWrapper
    foreach ($mode in 'Both','Fashion','Pocket','None') {
        Test-OfficeWrapper -Only $mode -expectedSeed 313006320
    }
    Test-OfficeWrapper -targetName Fashion
    Test-OfficeWrapper -Only Both -targetName Pocket
    Test-OfficeWrapper -targetName Pocket -expectedSeed 313006320
    foreach ($fault in 'guardAfter','pending','extraMerchant','nativeMissing','nativeLeak') {
        Test-OfficeWrapper $fault -targetName Pocket
    }
    Test-OfficeWrapper conflict Fashion -targetName Pocket
    Test-OfficeWrapper misplaced Both
    foreach ($fault in 'wrongFlag','stringFlag','alsoFreed','stringOther','onlyOther','wrongCase','noCheckpoint',
        'sameDoor','ordinaryAlias','otherRange','doorRange','readerRange','overflowCard','zeroCard','controlRange',
        'earlyRelease','wrongMerchant','wrongBit','wrongRole','wrongDoor','wrongReady','wrongOther','alsoUnlocked',
        'alsoLeft','alsoConfirmed','wrongOrder','extraEvent','peerDoor','peerOther','peerReader','peerControl',
        'peerCard','writeGuest','twoOpens','wrongAsset','unchangedHost','downedId','heldId') {
        Test-OfficeWrapper $fault -targetName Fashion
    }
    foreach ($side in 'Host','Guest') {
        $last = if ($side -eq 'Host') { 10 } else { 9 }
        foreach ($index in 0..$last) {
            Test-OfficeWrapper "omit$side$index" -targetName Pocket
            Test-OfficeWrapper "repeat$side$index" -targetName Pocket
        }
    }
    Test-OfficeWrapper guard
    Test-OfficeWrapper identical
    Test-OfficeWrapper crossWeather
    Test-OfficeWrapper hidden None
    Test-OfficeWrapper wrongNative Fashion
    foreach ($side in 'Host','Guest') {
        $last = if ($side -eq 'Host') { 13 } else { 14 }
        foreach ($index in 0..$last) {
            Test-OfficeWrapper "omit$index" Both $side
            Test-OfficeWrapper "repeat$index" Both $side
        }
    }
    foreach ($fault in 'profile','plugin','version','role','raw','route','level','seed','order','eligible','effective',
        'nativeLate','wrongProfileOrder','wrongHubOrder','nativeEarly','lock','position','overlap','swap','merchant','weather','hash','count','foreign','summary','exception','crash','noLog','noSummary') {
        Test-OfficeWrapper $fault Both
    }
    Write-Host 'PASS isolated Offices trials, paired generation, selective release, rejection cases and guard cleanup.'
} finally {
    foreach ($key in $keep.Keys) {
        if ($null -eq $keep[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$keep[$key]) }
    }
    $target = Get-Item -LiteralPath $fixtureRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic Offices path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
