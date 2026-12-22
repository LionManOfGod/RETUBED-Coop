# Run the wrapper in a disposable install with no game, user files or native plugin.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'starter-evidence-' + [guid]::NewGuid().ToString('N')
$fixtureRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$keep = @{}
$settings = 'RETUBED_ROOT','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB',
    'RETUBED_COOP_TRIAL_RESCUE_ROOM','RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_STARTER_ROOM'
foreach ($key in $settings) { $keep[$key] = [Environment]::GetEnvironmentVariable($key) }
$seen = [Collections.Generic.HashSet[guid]]::new()

function Write-StarterFixture([guid]$Fresh,[string]$Direction) {
    if (!$seen.Add($Fresh) -or $Fresh -eq [guid]::Empty) { throw 'Reused Starter Meat profile.' }
    $steps.Add($Direction)
    $enabled = $Direction -ceq 'guest'
    $effective = if ($enabled) { 1 } else { 2 }
    $placement = if ($enabled) { 'rooms=1 locks=2 position=-4,3,0,2' } else { 'rooms=0 locks=0 position=none' }
    $level = 'extref://footlong.base/FLevel_Bunker1_UpperReach'
    $hash = if ($enabled -or $problem -eq 'identical') { 'A494C8EC' } else { '705BC31F' }
    foreach ($side in 'Host','Guest') {
        $folder = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/profiles/$Fresh").FullName
        $logs = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/logs").FullName
        $path = Join-Path $logs ('player_20261222_00{0:0000}.log' -f $seen.Count)
        $flag = if ($side -eq $Direction) { 2 } else { 1 }
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $folder"
            '[Info   :   BepInEx] Loading [Facility Shuffle 1.12.0]'
            '[Info   :Facility Shuffle] Facility Shuffle ready.'
            "[Starter] Hub role=$side local=$flag"
            if ($side -eq 'Guest') { '[Campaign] Applying host route 1073741825' }
            '[Info   :Facility Shuffle] Seed -2000510018: Upper Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge'
            '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
            "[Facility] Beginning level generation of $level and seed 1662047190. Weather is extref:///"
            "[Starter] Layout role=$side local=$flag eligible=$enabled effective=$effective"
            "[Starter] Generated role=$side local=$flag $placement"
            "[Campaign] Generated seed=-2000510018 level=$level rooms=14 layout=$hash"
        )
        $report = @($path,'exceptions: 0 (0 distinct)','no crash')
        if ($problem -eq 'crossWeather' -and !$enabled) { $lines = $lines -creplace 'Weather is .*','Weather is other' }
        if ($side -eq $faultRole) {
            if ($problem -eq 'noLog') { continue }
            switch -Regex ($problem) {
                '^omit(\d+)$' { $lines = @($lines -cne $lines[[int]$Matches[1]]) }
                '^repeat(\d+)$' { $lines += $lines[[int]$Matches[1]] }
                '^profile$' { $lines[0] += '-stale' }
                '^plugin$' { $lines += '[Error  :Facility Shuffle] bad permutation' }
                '^version$' { $lines[1] = $lines[1].Replace('1.12.0','1.11.0') }
                '^role$' { $lines = $lines -creplace 'role=Guest','role=Host' }
                '^raw$' { $lines[-2] = $lines[-2].Replace('local=2','local=1') }
                '^route$' { $lines = $lines -creplace '1073741825','1073741827' }
                '^level$' { $lines = $lines -creplace 'UpperReach','InfectedReach' }
                '^seed$' { $lines = $lines -creplace '1662047190','12345' }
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

function Test-StarterWrapper([string]$problem,[string]$Only,[string]$faultRole='Guest') {
    $steps = [Collections.Generic.List[string]]::new()
    $options = @{}
    if ($Only) { $options.RescuedRole = $Only }
    $branches = if ($Only) { $Only.ToLowerInvariant() } else { 'guest host' }
    $reason = $null
    try { $output = [string[]]@(& "$fakeTests/CheckStarterMeat.ps1" @options 6>&1) }
    catch {
        $reason = $_.Exception.Message
        if (!$problem -or $reason -cnotmatch '^Invalid Starter Meat ') { throw }
    }
    if ($problem -and !$reason) { throw "Accepted invalid Starter Meat $problem." }
    $expected = if ($problem -eq 'guard') { 'roots guard finally' } else { "roots guard $branches finally" }
    if (($steps -join ' ') -cne $expected) { throw "Wrong Starter Meat guard sequence ($steps)." }
    foreach ($key in $settings[1..5]) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'inherited') { throw "Did not restore $key." }
    }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
    if (!$problem) {
        $wanted = @()
        if ($Only -ne 'Host') { $wanted += 'PASS Starter Meat Guest seed=-2000510018 layout=A494C8EC' }
        if ($Only -ne 'Guest') { $wanted += 'PASS Starter Meat Host seed=-2000510018 layout=705BC31F' }
        if (!$Only) { $wanted += 'PASS Starter Meat eligibility changed the Upper Reach layout.' }
        if ((($output -cmatch '^PASS Starter Meat ') -join '|') -cne ($wanted -join '|')) { throw 'Wrong Starter Meat proof.' }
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
    Copy-Item -LiteralPath "$PSScriptRoot/CheckStarterMeat.ps1" -Destination $fakeTests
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
        if ($problem -eq 'guard') { throw 'Invalid Starter Meat synthetic guard failure.' }
        & $Action
    } finally { $steps.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeScripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or !$FacilityShuffle -or $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or
    $env:RETUBED_COOP_TRIAL_STARTER_ROOM -cnotin 'guest','host' -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne 2 -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) {
    throw 'Wrong Starter Meat launcher settings.'
}
Write-StarterFixture $Session $env:RETUBED_COOP_TRIAL_STARTER_ROOM
'@
    Test-StarterWrapper
    Test-StarterWrapper -Only Guest
    Test-StarterWrapper -Only Host
    Test-StarterWrapper guard
    Test-StarterWrapper identical
    Test-StarterWrapper crossWeather
    Test-StarterWrapper hidden Host
    foreach ($side in 'Host','Guest') {
        $last = if ($side -eq 'Host') { 9 } else { 10 }
        foreach ($index in 0..$last) {
            Test-StarterWrapper "omit$index" Guest $side
            Test-StarterWrapper "repeat$index" Guest $side
        }
    }
    foreach ($fault in 'profile','plugin','version','role','raw','route','level','seed','order','eligible','effective',
        'lock','position','weather','hash','count','foreign','summary','exception','crash','noLog','noSummary') {
        Test-StarterWrapper $fault Guest
    }
    Write-Host 'PASS isolated Starter Meat trials, paired generation, rejection cases and guard cleanup.'
} finally {
    foreach ($key in $keep.Keys) {
        if ($null -eq $keep[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$keep[$key]) }
    }
    $target = Get-Item -LiteralPath $fixtureRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic Starter Meat path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
