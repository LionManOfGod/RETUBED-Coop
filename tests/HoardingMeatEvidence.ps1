# Run the wrapper in a disposable install with no game, user files or native plugin.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'hoarding-evidence-' + [guid]::NewGuid().ToString('N')
$fixtureRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$keep = @{}
$settings = 'RETUBED_ROOT','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB',
    'RETUBED_COOP_TRIAL_RESCUE_ROOM','RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_HOARDING_ROOM'
foreach ($key in $settings) { $keep[$key] = [Environment]::GetEnvironmentVariable($key) }
$seen = [Collections.Generic.HashSet[guid]]::new()

function Write-HoardingFixture([guid]$Fresh,[string]$Direction) {
    if (!$seen.Add($Fresh) -or $Fresh -eq [guid]::Empty) { throw 'Reused Hoarding Meat profile.' }
    $steps.Add($Direction)
    $capture.Id = $Fresh
    $enabled = $Direction -cin 'guest','release'
    $effective = if ($enabled) { 1 } else { 2 }
    $placement = if ($enabled) { 'rooms=1 locks=2 position=-4,3,0,2' } else { 'rooms=0 locks=0 position=none' }
    $level = 'extref://footlong.base/FacilityLevel/FLevel_Bunker5_Stilts'
    $hash = if ($enabled -or $problem -eq 'identical') { 'A494C8EC' } else { '705BC31F' }
    foreach ($side in 'Host','Guest') {
        $folder = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/profiles/$Fresh").FullName
        if ($Direction -eq 'release') {
            $suffix = '3_Hoarding'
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
        $path = Join-Path $logs ('player_20261222_00{0:0000}.log' -f $seen.Count)
        $flag = if ($side -eq $Direction) { 2 } else { 1 }
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $folder"
            '[Info   :   BepInEx] Loading [Facility Shuffle 1.15.0]'
            '[Info   :Facility Shuffle] Facility Shuffle ready.'
            "[Hoarding] Hub role=$side local=$flag"
            if ($side -eq 'Guest') { '[Campaign] Applying host route 1073741825' }
            "[Info   :Facility Shuffle] Seed ${expectedSeed}: Stilts -> Habs -> Offices -> Upper Reach -> Warehouses -> Bridge"
            '[Campaign] Facility Shuffle order=4,3,1,0,2,5'
            "[Facility] Beginning level generation of $level and seed ${expectedLevel}. Weather is extref:///"
            "[Hoarding] Layout role=$side local=$flag eligible=$enabled effective=$effective"
            if ($Direction -eq 'release' -and $problem -ne 'missingNative') { 'Room profile: extref://footlong.base/Room_Bunker_NPC_HoardingMeat' }
            "[Hoarding] Generated role=$side local=$flag $placement"
            "[Campaign] Generated seed=$expectedSeed level=$level rooms=14 layout=$hash"
        )
        if ($Direction -ceq 'release') {
            $release = @(
                '[Campaign] PASS locked press rejected and unlocked door=7'
                '[CardTrial] Trying SecCard_L0 then SecCard_L3 on SecLock_L3 (Footlong.Content.SecLockDef)'
                '[CardTrial] reader=2 target=(1, 2, 3) pickup=(2, 3, 4) min=(3, 4, 5) max=(4, 5, 6)'
                '[Release] Ready door=12 reader=2 local=1'
            )
            if ($side -ceq 'Guest') { $release += '[CardTrial] Holding 38' }
            $release += '[CardTrial] Rejected L0 and retained grip'
            $release += '[Release] Rejected door=12 reader=2 card=38 locked=True local=1'
            if ($problem -eq 'wrongLow') { $release[-1] = $release[-1].Replace('card=38','card=37') }
            if ($problem -eq 'openedLow') { $release[-1] = $release[-1].Replace('locked=True','locked=False') }
            if ($side -ceq 'Host') {
                $release += '[CardTrial] PASS downed guest blocked with valid held card'
                $release += '[Release] Downed door=12 reader=2 card=39 locked=True local=1'
                if ($problem -eq 'unlocked') { $release[-1] = $release[-1].Replace('locked=True','locked=False') }
                if ($problem -eq 'downedId') { $release[-1] = $release[-1].Replace('card=39','card=38') }
                $final = 2
                $key = 'extref://footlong.base/FacilityFlag/FoundMerchant_3_HoardingMeat'
                $progress = 2
                if ($problem -eq 'wrongFlag') { $progress = 1 }
                if ($problem -eq 'stringFlag') { $progress = '2' }
                if ($problem -eq 'otherFlag') { $key += '-other' }
                if ($problem -ne 'noCheckpoint') {
                    $slot = [IO.Directory]::CreateDirectory("$folder/coop/slot-1").FullName
                    $gzip = [IO.Compression.GZipStream]::new([IO.File]::Create("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Compress)
                    $writer = [IO.StreamWriter]::new($gzip)
                    $data = @{CoopFlags=@{$key=$progress}; ObjectiveProgress=@{}; RunningWorkOrdersRefs=@()
                        TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@()}
                    if ($problem -eq 'pending') { $data.CoopReceipts = @('unexpected') }
                    if ($problem -eq 'extraMerchant') { $data.CoopFlags['extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'] = 2 }
                    try { $writer.Write((@{Version=0;Data=$data} | ConvertTo-Json -Depth 5 -Compress)) }
                    finally { $writer.Dispose() }
                }
            } else {
                $release += '[CardTrial] Holding 39'
                if ($problem -eq 'heldId') { $release[-1] = '[CardTrial] Holding 40' }
                $final = 1
            }
            $control = 0
            $release += @(
                '[CardTrial] PASS guest keycard rejected then accepted once'
                '[Release] Accepted door=12 reader=2 card=39'
                "[Release] PASS door=12 reader=2 card=39 control=$control opens=1 local=$final"
            )
            switch ($problem) {
                'sameCard' { $release = $release -creplace '38','39' }
                'zeroLow' { $release = $release -creplace '38','0' }
                'overflowLow' { $release = $release -creplace '38','4294967296' }
                'wrongLevel' { $release[1] = $release[1].Replace('SecCard_L3','SecCard_L1') }
                'sameDoor' { $release = $release -creplace 'door=12','door=7' }
                'doorRange' { $release = $release -creplace 'door=12','door=200' }
                'readerRange' { $release = $release -creplace 'reader=2','reader=128' }
                'zeroCard' { $release = $release -creplace 'card=39','card=0' }
                'overflowCard' { $release = $release -creplace 'card=39','card=4294967296' }
                'controlRange' { $release = $release -creplace 'control=0','control=256' }
                'earlyRelease' { $release += $lines[-1]; $lines = $lines[0..($lines.Count-2)] }
            }
            if ($side -ceq 'Guest') {
                switch ($problem) {
                    'peerLow' { $release = $release -creplace '38','37' }
                    'peerDoor' { $release = $release -creplace 'door=12','door=13' }
                    'peerReader' { $release = $release -creplace 'reader=2','reader=3' }
                    'peerControl' { $release = $release -creplace 'control=0','control=-1' }
                    'peerCard' { $release = $release -creplace '39','40' }
                    'writeGuest' { $release[-1] = $release[-1].Replace('local=1','local=2') }
                    'twoOpens' { $release[-1] = $release[-1].Replace('opens=1','opens=2') }
                    'changedCard' { $release[-1] = $release[-1].Replace('card=39','card=40') }
                    'wrongOrder' { $release[-3],$release[-2] = $release[-2],$release[-3] }
                    'wrongAsset' { $release[1] = $release[1].Replace('SecLock_L3','SecLock_L1') }
                    'wrongReader' { $release[2] = $release[2].Replace('reader=2','reader=1') }
                    'extra' { $release += '[Release] unexpected' }
                }
            } elseif ($problem -eq 'unchangedHost') { $release[-1] = $release[-1].Replace('local=2','local=1') }
            if ($problem -cmatch "^(omit|repeat)$side([0-9]+)$") {
                $mark = $release[[int]$Matches[2]]
                if ($Matches[1] -ceq 'omit') { $release = $release -cne $mark } else { $release += $mark }
            }
            $lines += $release
        } elseif ($problem -eq 'misplaced') { $lines += '[Release] Ready door=12 reader=2 local=1' }
        $report = @($path,'exceptions: 0 (0 distinct)','no crash')
        if ($problem -eq 'crossWeather' -and !$enabled) { $lines = $lines -creplace 'Weather is .*','Weather is other' }
        if ($side -eq $faultRole) {
            if ($problem -eq 'noLog') { continue }
            switch -Regex ($problem) {
                '^omit(\d+)$' { $lines = @($lines -cne $lines[[int]$Matches[1]]) }
                '^repeat(\d+)$' { $lines += $lines[[int]$Matches[1]] }
                '^profile$' { $lines[0] += '-stale' }
                '^plugin$' { $lines += '[Error  :Facility Shuffle] bad permutation' }
                '^version$' { $lines[1] = $lines[1].Replace('1.15.0','1.11.0') }
                '^role$' { $lines = $lines -creplace 'role=Guest','role=Host' }
                '^raw$' { $lines[-2] = $lines[-2].Replace('local=2','local=1') }
                '^route$' { $lines = $lines -creplace '1073741825','1073741827' }
                '^level$' { $lines = $lines -creplace 'Stilts','InfectedReach' }
                '^seed$' { $lines = $lines -creplace [string]$expectedLevel,'12345' }
                '^wrongShuffle$' { $lines = $lines -creplace '4,3,1,0,2,5','4,3,0,1,2,5' }
                '^wrongRun$' { $lines = $lines -creplace 'Generated seed=[0-9]+','Generated seed=313005738' }
                '^wrongModifier$' { $lines += '[Starter] Hub role=Guest local=2' }
                '^order$' { $lines[-2],$lines[-3] = $lines[-3],$lines[-2] }
                '^eligible$' { $lines = $lines -creplace 'eligible=True','eligible=False' }
                '^effective$' { $lines = $lines -creplace 'effective=1','effective=2' }
                '^lock$' { $lines = $lines -creplace 'locks=2','locks=0' }
                '^position$' { $lines = $lines -creplace 'position=-4','position=4' }
                '^hidden$' { $lines[-2] = $lines[-2].Replace($placement,'rooms=1 locks=1 position=0,0,1,3') }
                '^weather$' { $lines = $lines -creplace 'Weather is .*','Weather is other' }
                '^hash$' { $lines = $lines -creplace 'layout=A494C8EC','layout=AAAABBBB' }
                '^count$' { $lines = $lines -creplace 'rooms=14','rooms=13' }
                '^foreign$' { $lines += '[Rescue] Hub role=Guest local=2' }
                '^summary$' { $report[0] += '-stale' }
                '^exception$' { $report[1] = 'exceptions: 1 (1 distinct)' }
                '^crash$' { $report[2] = 'crash' }
            }
        }
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        if ($problem -ne 'noSummary') { [IO.File]::WriteAllLines("$path.summary.txt",[string[]]$report) }
    }
}

function Test-HoardingWrapper([string]$problem,[string]$Only,[string]$faultRole='Guest',[switch]$Alternate) {
    $steps = [Collections.Generic.List[string]]::new()
    $options = @{}
    $expectedSeed = 313011249
    $expectedLevel = 1694457695
    if ($Alternate) {
        $expectedSeed = 313013883
        $expectedLevel = 1403771586
        $options.Seed = $expectedSeed
    }
    if ($Only) { $options.RescuedRole = $Only }
    $branches = if ($Only) { $Only.ToLowerInvariant() } else { 'guest host' }
    $reason = $null
    $capture = @{}
    $messages = [Collections.Generic.List[string]]::new()
    try { & "$fakeTests/CheckHoardingMeat.ps1" @options 6>&1 | ForEach-Object { $messages.Add([string]$_) } }
    catch {
        $reason = $_.Exception.Message
        if (!$problem -or $reason -cnotmatch '^Invalid Hoarding Meat ') { throw }
    }
    $output = $messages.ToArray()
    $markers = @($output -cmatch '^\[ShopArchive\]')
    if (!$problem -and ($Only -eq 'Release') -and $expectedSeed -eq 313011249) {
        $target = 'hoarding'
        if (!$capture.Id -or $markers.Count -ne 1 -or $markers[0] -cne "[ShopArchive] $target=$($capture.Id)" -or
            $output[-1] -cne $markers[0]) { throw 'Wrong Hoarding Meat archive source.' }
    } elseif ($markers.Count) { throw "Unexpected Hoarding Meat archive for $problem." }
    if ($problem -and !$reason) { throw "Accepted invalid Hoarding Meat $problem." }
    $expected = if ($problem -eq 'guard') { 'roots guard finally' } else { "roots guard $branches finally" }
    if (($steps -join ' ') -cne $expected) { throw "Wrong Hoarding Meat guard sequence ($steps)." }
    foreach ($key in $settings[1..5]) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'inherited') { throw "Did not restore $key." }
    }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
    if (!$problem) {
        $wanted = @()
        if ($Only -eq 'Release') { $wanted += "PASS Hoarding Meat Release seed=$expectedSeed layout=A494C8EC" }
        if (!$Only -or $Only -eq 'Guest') { $wanted += "PASS Hoarding Meat Guest seed=$expectedSeed layout=A494C8EC" }
        if (!$Only -or $Only -eq 'Host') { $wanted += "PASS Hoarding Meat Host seed=$expectedSeed layout=705BC31F" }
        if (!$Only) { $wanted += 'PASS Hoarding Meat eligibility changed the Stilts layout.' }
        if ((($output -cmatch '^PASS Hoarding Meat ') -join '|') -cne ($wanted -join '|')) { throw 'Wrong Hoarding Meat proof.' }
    }
}

try {
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    foreach ($key in $settings[1..5]) { [Environment]::SetEnvironmentVariable($key,'inherited') }
    $fakeProject = "$fixtureRoot/ModDev/Coop"
    $fakeTests = [IO.Directory]::CreateDirectory("$fakeProject/tests").FullName
    $fakeScripts = [IO.Directory]::CreateDirectory("$fakeProject/scripts").FullName
    $dummy = Join-Path ([IO.Directory]::CreateDirectory("$fakeProject/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](1,2,3))
    Copy-Item -LiteralPath "$PSScriptRoot/ShopProfiles.ps1" -Destination $fakeTests
    Copy-Item -LiteralPath "$PSScriptRoot/CheckHoardingMeat.ps1" -Destination $fakeTests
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
        if ($problem -eq 'guard') { throw 'Invalid Hoarding Meat synthetic guard failure.' }
        & $Action
        if ($problem -eq 'guardAfter') { throw 'Invalid Hoarding Meat post-guard failure.' }
    } finally { $steps.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeScripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or !$FacilityShuffle -or $env:RETUBED_COOP_TRIAL_SEED -cne [string]$expectedSeed -or
    $env:RETUBED_COOP_TRIAL_HOARDING_ROOM -cnotin 'guest','host','release' -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne 2 -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) {
    throw 'Wrong Hoarding Meat launcher settings.'
}
Write-HoardingFixture $Session $env:RETUBED_COOP_TRIAL_HOARDING_ROOM
'@
    Test-HoardingWrapper
    Test-HoardingWrapper -Alternate
    Test-HoardingWrapper seed Guest -Alternate
    Test-HoardingWrapper -Only Guest
    Test-HoardingWrapper -Only Host
    Test-HoardingWrapper -Only Release
    Test-HoardingWrapper -Only Release -Alternate
    foreach ($fault in 'guardAfter','pending','extraMerchant','nativeMissing','nativeLeak') {
        Test-HoardingWrapper $fault Release
    }
    Test-HoardingWrapper misplaced Guest
    foreach ($fault in 'missingNative','wrongAsset','wrongLevel','wrongReader','unlocked','downedId','heldId','wrongFlag',
        'stringFlag','otherFlag','noCheckpoint','sameDoor','doorRange','readerRange','zeroCard','overflowCard','sameCard',
        'wrongLow','openedLow','zeroLow','overflowLow','controlRange','earlyRelease','peerDoor','peerReader','peerControl',
        'peerCard','peerLow','writeGuest','twoOpens','changedCard','wrongOrder','extra','unchangedHost') {
        Test-HoardingWrapper $fault Release
    }
    foreach ($side in 'Host','Guest') {
        foreach ($index in 0..10) {
            Test-HoardingWrapper "omit$side$index" Release
            Test-HoardingWrapper "repeat$side$index" Release
        }
    }
    Test-HoardingWrapper guard
    Test-HoardingWrapper identical
    Test-HoardingWrapper crossWeather
    Test-HoardingWrapper hidden Host
    foreach ($side in 'Host','Guest') {
        $last = if ($side -eq 'Host') { 9 } else { 10 }
        foreach ($index in 0..$last) {
            Test-HoardingWrapper "omit$index" Guest $side
            Test-HoardingWrapper "repeat$index" Guest $side
        }
    }
    foreach ($fault in 'profile','plugin','version','role','raw','route','level','seed','order','eligible','effective',
        'wrongShuffle','wrongRun','wrongModifier','lock','position','weather','hash','count','foreign','summary','exception','crash','noLog','noSummary') {
        Test-HoardingWrapper $fault Guest
    }
    Write-Host 'PASS isolated Hoarding Meat trials, paired generation, L3 release, rejection cases and guard cleanup.'
} finally {
    foreach ($key in $keep.Keys) {
        if ($null -eq $keep[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$keep[$key]) }
    }
    $target = Get-Item -LiteralPath $fixtureRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic Hoarding Meat path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
