# Run the real wrapper against disposable scripts and paired log files only.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'rescue-evidence-' + [guid]::NewGuid().ToString('N')
$fixtureRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$keep = @{}
$settings = 'RETUBED_ROOT','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB',
    'RETUBED_COOP_TRIAL_RESCUE_ROOM','RETUBED_COOP_TRIAL_UNKNOWN_TEST','RETUBED_COOP_TRIAL_SEED'
foreach ($key in $settings) { $keep[$key] = [Environment]::GetEnvironmentVariable($key) }
$seen = [Collections.Generic.HashSet[guid]]::new()

function Write-RescueFixture([guid]$Fresh,[string]$Direction) {
    if (!$seen.Add($Fresh) -or $Fresh -eq [guid]::Empty) { throw 'Reused rescue profile.' }
    if ($env:OS -eq 'Windows_NT') {
        $locked = $false
        try { [IO.File]::Open($dummy,'Open','Write','ReadWrite').Dispose() }
        catch [IO.IOException] { $locked = $true }
        if (!$locked) { throw 'Rescue launcher can overwrite pinned plugin.' }
    }
    $steps.Add($Direction)
    $enabled = $Direction -cin 'guest','release'
    $route = if ($expectedSeed -eq 313005738) { '2,0,4,3,1,5' } else { '2,0,1,4,3,5' }
    $names = if ($expectedSeed -eq 313005738) { 'Warehouses -> Upper Reach -> Stilts -> Habs -> Offices -> Bridge' }
             else { 'Warehouses -> Upper Reach -> Offices -> Stilts -> Habs -> Bridge' }
    $levelSeed = if ($expectedSeed -eq 313005738) { 1630029881 } else { 165649523 }
    $level = 'extref://footlong.base/FLevel_Bunker3_Warehouses'
    $fingerprint = if ($enabled -or $problem -eq 'identical') { '8877ABCD' } else { 'A9F1DE63' }
    $total = if ($enabled -or $problem -eq 'identical') { 37 } else { 36 }
    $effective = if ($enabled) { 1 } else { 2 }
    $placement = if ($enabled) { 'rooms=1 locks=2 position=-4,3,0,2' } else { 'rooms=0 locks=0 position=none' }
    foreach ($side in 'Host','Guest') {
        $folder = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/profiles/$Fresh").FullName
        $logs = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/logs").FullName
        $stamp = [datetime]::new(2026,12,22,0,0,0,[DateTimeKind]::Utc).AddSeconds($seen.Count)
        $path = Join-Path $logs ('player_' + $stamp.ToString('yyyyMMdd_HHmmss',[cultureinfo]::InvariantCulture) + '.log')
        $flag = if ($side -eq $Direction) { 2 } else { 1 }
        $lines = @(
            '[Info   :   BepInEx] Loading [Facility Shuffle 1.12.0]'
            '[Info   :Facility Shuffle] Facility Shuffle ready.'
            "[Recomp] user data folder (-recomp-userdata): $folder"
            "[Rescue] Hub role=$side local=$flag"
            if ($side -eq 'Guest') { '[Campaign] Applying host route 1073741825' }
            "[Info   :Facility Shuffle] Seed $($expectedSeed): $names"
            "[Campaign] Facility Shuffle order=$route"
            "[Facility] Beginning level generation of $level and seed $levelSeed. Weather is extref://footlong.base/FacilityWeather/FW_Confetti"
            "[Rescue] Layout role=$side local=$flag eligible=$enabled effective=$effective"
            if ($enabled) { 'Room profile: extref://footlong.base/Room_Bunker_CannedMeat' }
            "[Rescue] Generated role=$side local=$flag $placement"
            "[Campaign] Generated seed=$expectedSeed level=$level rooms=$total layout=$fingerprint"
        )
        if ($Direction -ceq 'release') {
            $release = @(
                '[Campaign] PASS locked press rejected and unlocked door=7'
                '[Release] Ready door=12 reader=2 local=1'
                '[CardTrial] Rejected L0 and retained grip'
            )
            if ($side -ceq 'Host') {
                $release += '[CardTrial] PASS downed guest blocked with valid held card'
                $final = 2
                $key = 'extref://footlong.base/FacilityFlag/CannedMeat'
                $progress = 2
                if ($problem -eq 'wrongFlag') { $progress = 1 }
                if ($problem -eq 'stringFlag') { $progress = '2' }
                if ($problem -eq 'otherFlag') { $key += '-other' }
                if ($problem -ne 'noCheckpoint') {
                    $slot = [IO.Directory]::CreateDirectory("$folder/coop/slot-1").FullName
                    $gzip = [IO.Compression.GZipStream]::new([IO.File]::Create("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Compress)
                    $writer = [IO.StreamWriter]::new($gzip)
                    try { $writer.Write((@{Data=@{CoopFlags=@{$key=$progress}}} | ConvertTo-Json -Depth 5 -Compress)) }
                    finally { $writer.Dispose() }
                }
            } else { $final = 1 }
            $control = if ($expectedSeed -eq 313005872) { -1 } else { 0 }
            $release += @(
                '[CardTrial] PASS guest keycard rejected then accepted once'
                '[Release] Accepted door=12 reader=2 card=39'
                "[Release] PASS door=12 reader=2 card=39 control=$control opens=1 local=$final"
            )
            switch ($problem) {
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
                    'peerDoor' { $release = $release -creplace 'door=12','door=13' }
                    'peerReader' { $release = $release -creplace 'reader=2','reader=3' }
                    'peerControl' { $release = $release -creplace 'control=0','control=-1' }
                    'peerCard' { $release = $release -creplace 'card=39','card=40' }
                    'writeGuest' { $release[-1] = $release[-1].Replace('local=1','local=2') }
                    'twoOpens' { $release[-1] = $release[-1].Replace('opens=1','opens=2') }
                    'changedCard' { $release[-1] = $release[-1].Replace('card=39','card=40') }
                    'wrongOrder' { $release = $release[0,1,2,4,3,5] }
                    'extra' { $release += '[Release] unexpected' }
                }
            } elseif ($problem -eq 'unchangedHost') { $release[-1] = $release[-1].Replace('local=2','local=1') }
            if ($problem -cmatch "^(omit|repeat)$side([0-6])$") {
                $mark = $release[[int]$Matches[2]]
                if ($Matches[1] -ceq 'omit') { $release = $release -cne $mark } else { $release += $mark }
            }
            $lines += $release
        } elseif ($problem -eq 'misplaced') { $lines += '[Release] Ready door=12 reader=2 local=1' }
        $exceptions = 0
        if ($side -eq 'Guest') {
            switch ($problem) {
                'version' { $lines[0] = $lines[0].Replace('1.12.0','1.11.0') }
                'plugin' { $lines += '[Error  : Facility Shuffle] failure' }
                'noReady' { $lines = $lines -cne $lines[1] }
                'wrongRoute' { $lines[4] = '[Campaign] Applying host route 1073741827' }
                'wrongSeed' { $lines[5] = $lines[5].Replace('Warehouses','Habs') }
                'foreign' { $lines += '[Office] Hub role=Guest fashion=2 pocket=1' }
                'absent' { $lines = $lines -cne $lines[-3] }
                'nativeLate' { $lines[-3],$lines[-2] = $lines[-2],$lines[-3] }
                'nativeEarly' { $lines[-3],$lines[-4] = $lines[-4],$lines[-3] }
                'extraNative' { $lines += 'Room profile: extref://footlong.base/Room_Bunker_CannedMeat' }
                'weather' { $lines = $lines -creplace 'FW_Confetti','FW_Chill' }
                'wrongProfileOrder' { $lines[2],$lines[3] = $lines[3],$lines[2] }
                'wrongHubOrder' { $lines[3],$lines[4] = $lines[4],$lines[3] }
                'profile' { $lines[2] += '-stale' }
                'role' { $lines = $lines -creplace 'role=Guest','role=Host' }
                'local' { $lines[-2] = $lines[-2].Replace('local=2','local=1') }
                'route' { $lines[-6] = '[Campaign] Facility Shuffle order=2,0,1,4,3,5' }
                'seed' { $lines[-5] = $lines[-5].Replace("$levelSeed",'9876') }
                'eligibility' { $lines[-4] = $lines[-4].Replace('eligible=True','eligible=False') }
                'lock' { $lines[-2] = $lines[-2].Replace('locks=2','locks=0') }
                'position' { $lines[-2] = $lines[-2].Replace('-4,3','-4,4') }
                'hidden' { $lines[-2] = $lines[-2].Replace($placement,'rooms=1 locks=1 position=-4,3,0,2') }
                'layout' { $lines[-1] = $lines[-1].Replace($fingerprint,'FEEDBEEF') }
                'count' { $lines[-1] = $lines[-1].Replace("rooms=$total",'rooms=49') }
                'duplicate' { $lines += $lines[-2] }
                'order' { $lines[-4],$lines[-2] = $lines[-2],$lines[-4] }
                'exception' { $exceptions = 1 }
            }
        }
        if ($side -eq 'Guest' -and $problem -eq 'missing') { continue }
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        # All previous logs share the same write time. Choose solely by fresh path and profile.
        [IO.File]::SetLastWriteTimeUtc($path,$stamp.AddSeconds(-$seen.Count))
        $report = @($path,"exceptions: $exceptions ($exceptions distinct)",'no crash')
        if ($side -eq 'Guest' -and $problem -eq 'crash') { $report[2] = 'crash' }
        if ($side -eq 'Guest' -and $problem -eq 'summary') { $report[0] += '-stale' }
        [IO.File]::WriteAllLines("$path.summary.txt",[string[]]$report)
    }
}

function Test-RescueWrapper([string]$problem,[string]$Only,[int]$expectedSeed=313005738) {
    $steps = [Collections.Generic.List[string]]::new()
    $options = @{}
    if ($Only) { $options.RescuedRole = $Only }
    if ($expectedSeed -ne 313005738) { $options.Seed = $expectedSeed }
    $branches = if ($Only) { $Only.ToLowerInvariant() } else { 'guest host' }
    $reason = $null
    try { $output = [string[]]@(& "$fakeTests/CheckRescueRoom.ps1" @options 6>&1) }
    catch {
        $reason = $_.Exception.Message
        if (!$problem -or $reason -cnotmatch '^Invalid rescue ') { throw }
    }
    if ($problem -and !$reason) { throw "Accepted invalid rescue $problem." }
    $expectedSteps = if ($problem -eq 'guard') { 'roots guard finally' } else { "roots guard $branches finally" }
    if (($steps -join ' ') -cne $expectedSteps) { throw "Wrong rescue guard sequence ($steps)." }
    foreach ($key in $settings[1..5]) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'inherited') { throw "Did not restore $key." }
    }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
    if (!$problem) {
        $wanted = @()
        if ($Only -eq 'Release') { $wanted += "PASS rescue Release seed=$expectedSeed layout=8877ABCD" }
        if (!$Only -or $Only -eq 'Guest') { $wanted += "PASS rescue Guest seed=$expectedSeed layout=8877ABCD" }
        if (!$Only -or $Only -eq 'Host') { $wanted += "PASS rescue Host seed=$expectedSeed layout=A9F1DE63" }
        if (!$Only) { $wanted += 'PASS rescue eligibility changed the Warehouses layout.' }
        if ((($output -cmatch '^PASS rescue ') -join '|') -cne ($wanted -join '|')) { throw "Wrong rescue proof ($output)." }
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
    Copy-Item -LiteralPath "$PSScriptRoot/CheckRescueRoom.ps1" -Destination $fakeTests
    Set-Content -LiteralPath "$fakeTests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $fixtureRoot) { throw 'Wrong isolated install.' }
    $steps.Add('roots')
    'save'
    'vault'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'save,vault') { throw 'Wrong rescue guard paths.' }
    $steps.Add('guard')
    try {
        if ($problem -eq 'guard') { throw 'Invalid rescue synthetic guard failure.' }
        & $Action
    } finally { $steps.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeScripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or !$FacilityShuffle -or $env:RETUBED_COOP_TRIAL_SEED -cne "$expectedSeed" -or
    $env:RETUBED_COOP_TRIAL_RESCUE_ROOM -cnotin 'guest','host','release' -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne 2 -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) {
    throw 'Wrong rescue launcher settings.'
}
Write-RescueFixture $Session $env:RETUBED_COOP_TRIAL_RESCUE_ROOM
'@
    Test-RescueWrapper
    Test-RescueWrapper -Only Guest -expectedSeed 313005872
    Test-RescueWrapper -Only Host
    Test-RescueWrapper -Only Release
    Test-RescueWrapper -Only Release -expectedSeed 313005872
    Test-RescueWrapper misplaced Guest
    foreach ($fault in 'wrongFlag','stringFlag','otherFlag','noCheckpoint','sameDoor','doorRange','readerRange',
        'zeroCard','overflowCard','controlRange','earlyRelease','peerDoor','peerReader','peerControl','peerCard',
        'writeGuest','twoOpens','changedCard','wrongOrder','extra','unchangedHost') {
        Test-RescueWrapper $fault Release
    }
    foreach ($peerName in 'Host','Guest') {
        $last = if ($peerName -eq 'Host') { 6 } else { 5 }
        foreach ($index in 0..$last) {
            Test-RescueWrapper "omit$peerName$index" Release
            Test-RescueWrapper "repeat$peerName$index" Release
        }
    }
    Test-RescueWrapper guard
    Test-RescueWrapper identical
    Test-RescueWrapper hidden Host
    Test-RescueWrapper extraNative Host
    Test-RescueWrapper weather Guest 313005872
    foreach ($fault in 'wrongProfileOrder','wrongHubOrder','nativeEarly','nativeLate','extraNative','foreign','weather','absent','wrongRoute','wrongSeed','version','plugin','noReady',
        'profile','role','local','route','seed','eligibility','lock','position','layout','count','duplicate','order','exception','crash','summary','missing') {
        Test-RescueWrapper $fault Guest
    }
    Write-Host 'PASS rescue release marker order, exact pair, card, control and saved host flag.'
    Write-Host 'PASS isolated rescue pair roles, generation, placement, layouts and guard cleanup.'
} finally {
    foreach ($key in $keep.Keys) {
        if ($null -eq $keep[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$keep[$key]) }
    }
    $target = Get-Item -LiteralPath $fixtureRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic rescue path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
