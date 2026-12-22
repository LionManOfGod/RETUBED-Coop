# Synthetic validation only. No job, game process or real profiles.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ThirdLauncher.ps1"

function Assert-ThirdRefusal([scriptblock]$Action, [string]$Reason) {
    try { & $Action 6>$null }
    catch {
        if (!$_.Exception.Message.StartsWith($Reason,[StringComparison]::Ordinal)) { throw }
        return
    }
    throw "Accepted invalid third observer fixture ($Reason)."
}

function Assert-ThirdLogMutation([string]$Role,[string[]]$Lines,[string]$Reason,[switch]$Summary) {
    $path = $files[$Role]
    if ($Summary) { $path += '.summary.txt' }
    $saved = [IO.File]::ReadAllBytes($path)
    try {
        [IO.File]::WriteAllLines($path,$Lines)
        Assert-ThirdRefusal { Assert-ThirdLogs $lab $id $since } $Reason
    } finally {
        [IO.File]::WriteAllBytes($path,$saved)
    }
}

$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build')).FullName
$name = 'third-evidence-' + [guid]::NewGuid().ToString('N')
$folder = Join-Path $parent $name
$root = (New-Item -ItemType Directory -Path $folder).FullName
$lab = Join-Path $root 'lab'
$id = [guid]::NewGuid()
$other = [guid]::NewGuid()
$prior = @{}
try {
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) { $prior[$entry.Name] = $entry.Value }
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
    $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
    $env:RETUBED_COOP_TRIAL_REPAIR = '3'
    $env:RETUBED_COOP_TRIAL_HAND_STACK = '1'
    $env:RETUBED_COOP_TRIAL_DISCONNECT = '1'
    $env:RETUBED_COOP_TRIAL_OUTFIT_LOSS = '1'

    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $id 'host' } 'Invalid observer role'
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab ([guid]::Empty) Host } 'Invalid observer role'
    $env:RETUBED_COOP_TRIAL_REPAIR = '2'
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $id Host } 'Third observer requires'
    $env:RETUBED_COOP_TRIAL_REPAIR = '3'
    $env:RETUBED_COOP_TRIAL_REJOIN = 'write'
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $id Host } 'Conflicting observer fixture'
    [Environment]::SetEnvironmentVariable('RETUBED_COOP_TRIAL_REJOIN',[NullString]::Value)
    $bad = [IO.Directory]::CreateDirectory("$lab\PairObserver").FullName + '\logs'
    [IO.File]::WriteAllText($bad,'file')
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $id Host } 'Expected an ordinary observer lab directory'
    [IO.File]::Delete($bad)
    [IO.Directory]::CreateDirectory("$lab\PairGuest\profiles\$other") | Out-Null
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $other Host } 'Expected a fresh Guest profile'
    Assert-ThirdLaunch $lab $id Host
    if (!(Test-Path -LiteralPath "$lab\third-$id" -PathType Container) -or
        @(Get-ChildItem -LiteralPath "$lab\third-$id" -Force).Count) { throw 'Missing empty rendezvous.' }

    # Start-Hub sets SWITCH=0 on the host before it creates the two guest jobs.
    $env:RETUBED_COOP_TRIAL_SWITCH = '0'
    $env:RETUBED_COOP_TRIAL_THIRD = "$id"
    $env:RETUBED_COOP_TRIAL_ROLE = 'Guest'
    Assert-ThirdLaunch $lab $id Guest
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $id Observer } 'Third observer requires'
    $env:RETUBED_COOP_TRIAL_ROLE = 'Observer'
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $other Observer } 'Third observer requires'
    $env:RETUBED_COOP_TRIAL_THIRD = "$other"
    Assert-ThirdRefusal { Assert-ThirdLaunch $lab $other Observer } 'Third observer rendezvous missing'
    $env:RETUBED_COOP_TRIAL_THIRD = "$id"
    Assert-ThirdLaunch $lab $id Observer

    $since = (Get-Date).AddSeconds(-2)
    $files = @{}
    $lines = @{}
    $players = @{ Host='18446744073709551614'; Guest='22'; Observer='33' }
    $ports = @{ Host=28761; Guest=62001; Observer=62002 }
    $roster = "[Third] Roster host=$($players.Host) guest=22 observer=33"
    $generated = '[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=6B28D79E'
    $passed = '[Third] PASS observer tracking'
    foreach ($role in 'Host','Guest','Observer') {
        $base = Join-Path $lab "Pair$role"
        $logs = [IO.Directory]::CreateDirectory("$base\logs").FullName
        $profile = [IO.Directory]::CreateDirectory("$base\profiles\$id").FullName
        $file = "$logs\player_20261222_120000.log"
        $files[$role] = $file
        $lines[$role] = @(
            "[Recomp] user data folder (-recomp-userdata): $profile"
            "[Third] Bound role=$role player=$($players[$role]) port=$($ports[$role]) session=$id"
            if ($role -eq 'Host') { $roster }
            $generated
            if ($role -eq 'Observer') { $passed }
        )
        [IO.File]::WriteAllLines($file,[string[]]$lines[$role])
        [IO.File]::WriteAllLines("$file.summary.txt",[string[]]@($file,'exceptions: 0 (0 distinct)','no crash'))
    }
    Assert-ThirdLogs $lab $id $since 6>$null

    $viewer = $lines.Observer
    $server = $lines.Host
    Assert-ThirdLogMutation Observer ($viewer -replace 'PairObserver','PairGuest') 'Wrong profile'
    Assert-ThirdLogMutation Observer ($viewer -replace 'role=Observer','role=Guest') 'Missing unique'
    Assert-ThirdLogMutation Observer ($viewer -replace "session=$id","session=$other") 'Missing unique'
    Assert-ThirdLogMutation Observer ($viewer + $viewer[1]) 'Missing unique'
    Assert-ThirdLogMutation Observer ($viewer -replace 'port=62002','port=62001') 'Duplicate player'
    Assert-ThirdLogMutation Host ($server -replace 'port=28761','port=62000') 'Duplicate player'
    Assert-ThirdLogMutation Observer ($viewer -replace 'player=33','player=22') 'Duplicate player'
    Assert-ThirdLogMutation Observer ($viewer -replace 'layout=6B28D79E','layout=DEADBEEF') 'Missing matching'
    Assert-ThirdLogMutation Host ($server -replace 'observer=33','observer=22') 'Host roster differs'
    Assert-ThirdLogMutation Host $server[0,1,3,2] 'Missing host roster'
    Assert-ThirdLogMutation Guest ($lines.Guest + $roster) 'Only host may report'
    Assert-ThirdLogMutation Observer $viewer[0,1,3,2] 'Missing independent'
    Assert-ThirdLogMutation Observer ($viewer + '[OutfitLoss] received seq=1') 'Missing independent'
    Assert-ThirdLogMutation Guest ($lines.Guest + $passed) 'Unexpected observer'
    Assert-ThirdLogMutation Observer @($files.Observer,'exceptions: 0 (0 distinct)','crash') 'Wrong profile' -Summary
    Assert-ThirdRefusal { Assert-ThirdLogs $lab $id (Get-Date).AddMinutes(1) } 'Expected one fresh Host'
    Assert-ThirdLogs $lab $id $since 6>$null
    Write-Host 'PASS third observer launcher roles, fresh profiles, session, endpoints, roster, layout and clean logs'
} finally {
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
    }
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    if ((Resolve-Path -LiteralPath $root).Path -ne $folder -or (Split-Path -Leaf $root) -cnotmatch '^third-evidence-[0-9a-f]{32}$') {
        throw 'Unexpected synthetic evidence directory.'
    }
    Remove-Item -LiteralPath $root -Recurse -Force
}
