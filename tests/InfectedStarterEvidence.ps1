# Exercise the shuffled wrapper and real eight-drop verifier inside a disposable fake install.
$ErrorActionPreference = 'Stop'
$base = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'infected-' + [guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path $base.FullName $name)).FullName
$prior = @{}
foreach ($key in 'RETUBED_ROOT','RETUBED_COOP_TRIAL_INFECTED_STARTER','RETUBED_COOP_TRIAL_OFFICE_ROOM',
    'RETUBED_COOP_TRIAL_STARTER_ROOM','RETUBED_COOP_PURCHASE_LAB','RETUBED_COOP_TRADE_INTERRUPT') {
    $prior[$key] = [Environment]::GetEnvironmentVariable($key)
}

function Write-InfectedLogs([guid]$Fresh) {
    if ($Fresh -eq $sourceId -or $Fresh -eq [guid]::Empty) { throw 'Invalid session.' }
    $trace.Add('launch')
    if ($problem -eq 'handsLaunch') {
        foreach ($key in 'REPEAT_HANDS','TRAVEL_HANDS','SHORT_SLIDES','COLD_RETURN') {
            if ([Environment]::GetEnvironmentVariable("RETUBED_COOP_TRIAL_$key") -ne '1') { throw "Missing $key" }
        }
        throw 'Expected synthetic hands launch.'
    }
    $eligible = $chosen -eq 'Guest'
    $effective = if ($eligible) { 1 } else { 2 }
    $map = 'extref://footlong.base/FacilityLevel/FLevel_Bunker1_InfectedReach'
    $habs = 'extref://footlong.base/FacilityLevel/FLevel_Bunker4_Habs'
    $identity = [guid]::NewGuid()
    foreach ($n in 0..2) {
        $side = if ($n) { 'Guest' } else { 'Host' }
        $raw = if ($side -eq $chosen) { 2 } else { 1 }
        $id = if ($n -eq 2) { [guid]::NewGuid() } else { $Fresh }
        if ($n -eq 2 -and $problem -eq 'sameReader') { $id = $Fresh }
        if ($n -eq 2 -and $problem -eq 'emptyReader') { $id = [guid]::Empty }
        if ($n -eq 1 -and $problem -eq 'wrongWriter') { $id = [guid]::NewGuid() }
        $folder = [IO.Directory]::CreateDirectory("$fake/build/lab/Pair$side/profiles/$id").FullName
        if ($n) {
            $coop = [IO.Directory]::CreateDirectory("$folder/coop").FullName
            if ($n -eq 2 -and $problem -eq 'otherGuest') { $identity = [guid]::NewGuid() }
            if ($n -ne 2 -or $problem -ne 'missingGuest') {
                [IO.File]::WriteAllBytes("$coop/player.id",$identity.ToByteArray())
            }
        }
        if ($problem -eq 'wrongRole' -and $n -eq 1) { $folder = $folder.Replace('PairGuest','PairHost') }
        $logsDir = [IO.Directory]::CreateDirectory("$fake/build/lab/Pair$side/logs").FullName
        $log = "$logsDir/player_20261222_02510$n.log"
        $stageZero = !$secondStage -or $n -lt 2
        $phase = if ($n -eq 2) { 'Rejoin' } else { 'Hub' }
        $record = @(
            '[Info   :   BepInEx] Loading [Facility Shuffle 1.16.0]'
            '[Info   :Facility Shuffle] Facility Shuffle ready.'
            "[Recomp] user data folder (-recomp-userdata): $folder"
            if (!$n) {
                '[Orders] Restored host work orders.'
                '[Stash] Loaded host=True items=0'
                '[Stash] Loaded host=False items=0'
            }
            if ($stageZero -or $problem -eq 'habsMarker') { "[Starter] $phase role=$side local=$raw" }
            if ($n) { '[Campaign] Applying host route 1073741827' }
            '[Info   :Facility Shuffle] Seed -2000510018: Infected Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge'
            '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
            if ($stageZero) {
                "[Facility] Beginning level generation of $map and seed 1662047190. Weather is extref:///"
                "[Starter] Layout role=$side local=$raw eligible=$eligible effective=$effective"
                if ($eligible -or $problem -eq 'extraNative') { 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat' }
                $placement = if ($eligible) { 'rooms=1 locks=1 position=3,4,-1,0' } else { 'rooms=0 locks=0 position=none' }
                "[Starter] Generated role=$side local=$raw $placement"
                '[Campaign] Doors=19 controls=17 multi=0'
                "[Campaign] Generated seed=-2000510018 level=$map rooms=18 layout=1C39998C"
                if ($n) { '[Rejoin] Saved guest return ticket.' }
            }
            if ($secondStage) {
                "[Facility] Beginning level generation of $habs and seed 386793928. Weather is extref:///"
                '[Campaign] Doors=29 controls=17 multi=0'
                "[Campaign] Generated seed=-2000510018 level=$habs rooms=32 layout=6AFF596A"
                if ($n -and $problem -ne 'ticket') { '[Rejoin] Saved guest return ticket.' }
            }
            if (!$n) {
                'Reconnected to standing avatar.'
                'PASS parked guest excluded from threat memory.'
                'PASS only a fresh sighting targets the reconnected guest.'
                foreach ($drop in 1..8) {
                    if ($drop -ne 8 -or $problem -ne 'drops') { "[Disconnect] Dropped wearable item seed=$drop" }
                }
            } elseif ($n -eq 1) { '[Rejoin] PASS quitting original guest.' }
            else { '[Rejoin] PASS preserved guest damage and eight drop receipts.' }
        )
        if ($problem -eq 'wrongDecision' -and $n -eq 1) { $record = $record -creplace 'eligible=False','eligible=True' }
        if ($problem -eq 'weather') { $record = $record -creplace 'Weather is extref:///','Weather is other' }
        if ($problem -eq 'wrongLevel') { $record = $record -creplace 'InfectedReach','UpperReach' }
        if ($problem -eq 'lateNative' -and $n -eq 2) {
            $native = 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat'
            $record = @($record -cne $native) + $native
        }
        if ($n -eq 2 -and $problem -eq 'readerTicket') { $record += '[Rejoin] Saved guest return ticket.' }
        if ($n -eq 2 -and $problem -eq 'readerError') { $record += '[Error  :Multiplayer by LionManOfGod] Rejoin failure.' }
        [IO.File]::WriteAllLines($log,[string[]]$record)
        if (!$n) { $server = $log }
        if ($n -eq 1) { $writerLog = $log }
        if ($n -eq 2 -and $problem -ne 'shortHost') { Add-Content -LiteralPath $server -Value 'Host still running.' }
        if ($n -or $problem -eq 'shortHost') {
            if ($problem -ne 'noFinal') { Add-Content -LiteralPath $log -Value '[PortTest] gap coverage final: fixture' }
            $path = if ($n -eq 2 -and $problem -eq 'otherSummary') { $writerLog } else { $log }
            [IO.File]::WriteAllLines("$log.summary.txt",[string[]]@($path,'exceptions: 0 (0 distinct)','no crash'))
        }
        Start-Sleep -Milliseconds 25
    }
    if ($problem -ne 'shortHost') {
        Add-Content -LiteralPath $server -Value '[PortTest] gap coverage final: fixture'
        [IO.File]::WriteAllLines("$server.summary.txt",[string[]]@($server,'exceptions: 0 (0 distinct)','no crash'))
    }
    if ($problem -eq 'overlap') { [IO.File]::SetLastWriteTimeUtc("$writerLog.summary.txt",[datetime]::UtcNow) }
    if ($problem -eq 'staleSummary') { Add-Content -LiteralPath $log -Value 'Text after shutdown.' }
}

function Test-InfectedCase([string]$problem,[string]$failure,[string]$chosen='Host',[bool]$secondStage=$true) {
    $trace = [Collections.Generic.List[string]]::new()
    $fake = "$fixture/$problem/ModDev/Coop"
    $tests = [IO.Directory]::CreateDirectory("$fake/tests").FullName
    $scripts = [IO.Directory]::CreateDirectory("$fake/scripts").FullName
    foreach ($script in 'InfectedStarter','RepeatHands','ShuffledGuestRestart','GuestRestart') {
        Copy-Item -LiteralPath "$PSScriptRoot/$script.ps1" -Destination $tests
    }
    $sourceId = [guid]::NewGuid()
    $slot = [IO.Directory]::CreateDirectory("$fake/build/lab/PairHost/profiles/$sourceId/coop/slot-1").FullName
    $dll = "$fake/build/RetubedCoop.dll"
    [IO.File]::WriteAllBytes($dll,[byte[]](3,4))
    Set-Content -LiteralPath "$slot/run-history.json" -Value '[{"depthLevel":5,"died":false}]'
    $flags = @{}
    if ($problem -ne 'missingDefault') {
        $flags['extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'] = switch ($problem) {
            'already' { 2 }
            'string' { '1' }
            default { 1 }
        }
    }
    $stream = [IO.Compression.GZipStream]::new([IO.File]::Create("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Compress)
    $writer = [IO.StreamWriter]::new($stream)
    try { $writer.Write((@{Data=@{CoopFlags=$flags}} | ConvertTo-Json -Depth 6 -Compress)) }
    finally { $writer.Dispose() }
    Set-Content -LiteralPath "$tests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne "$fixture/$problem" -and $InstallRoot -ne [IO.Path]::GetFullPath("$fixture/$problem")) { throw 'Wrong install.' }
    'synthetic'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if ($Roots.Count -ne 1 -or $Roots[0] -cne 'synthetic') { throw 'Wrong roots.' }
    $trace.Add('guard')
    try { & $Action } finally { $trace.Add('end') }
}
'@
    Set-Content -LiteralPath "$scripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or !$FacilityShuffle -or $env:RETUBED_COOP_TRIAL_REJOIN -cne 'write' -or
    $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or $env:RETUBED_COOP_TRIAL_INFECTED_STARTER -cne '1' -or
    $env:RETUBED_COOP_TRIAL_REJOIN_SECOND -ne [int]$secondStage -or
    $env:RETUBED_COOP_TRIAL_STARTER_ROOM -cne $chosen.ToLowerInvariant() -or
    (Test-Path Env:RETUBED_COOP_TRIAL_OFFICE_ROOM) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB) -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT)) { throw 'Wrong synthetic settings.' }
Write-InfectedLogs $Session
'@
    $reason = $null
    try {
        if ($problem -eq 'handsLaunch') {
            & "$tests/RepeatHands.ps1" -CompletedProfile $sourceId -InfectedStarter $chosen
        } else {
            $since = Get-Date
            $result = & "$tests/ShuffledGuestRestart.ps1" -CompletedProfile $sourceId -InfectedStarter $chosen -SecondFacility:$secondStage 6>&1
            if ($problem -eq 'bounded') {
                $until = Get-Date
                Start-Sleep -Milliseconds 25
                Set-Content -LiteralPath "$fake/build/lab/PairGuest/logs/player_20261222_035101.log" -Value 'Later unassociated guest.'
                $result = & "$tests/ShuffledGuestRestart.ps1" -VerifySince $since -VerifyUntil $until -InfectedStarter $chosen -SecondFacility:$secondStage 6>&1
            }
        }
    } catch { $reason = $_.Exception.Message }
    if ($failure) {
        if (!$reason -or !$reason.StartsWith($failure)) { throw "Unexpected $problem result ($reason)." }
    } elseif ($reason -or "$result" -notmatch "PASS Infected Starter rescued=$chosen " -or "$result" -notmatch 'eight distinct host drops') {
        throw "Missing synthetic $problem proof ($reason)."
    }
    $expected = if ($problem -in 'already','string') { '' } else { 'guard launch end' }
    if (($trace -join ' ') -cne $expected) { throw "Wrong guard sequence $problem." }
    [IO.File]::Open($dll,'Open','ReadWrite','None').Dispose()
    foreach ($key in $prior.Keys) {
        if ($key -ne 'RETUBED_ROOT' -and [Environment]::GetEnvironmentVariable($key) -cne 'inherited') {
            throw "Leaked $key."
        }
    }
}

try {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,'inherited') }
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    Test-InfectedCase hidden
    Test-InfectedCase bounded
    Test-InfectedCase shortHost 'Expected one continuous shuffled host'
    Test-InfectedCase overlap 'Overlapping shuffled guest'
    Test-InfectedCase readerTicket 'Unexpected shuffled guest ticket count.'
    Test-InfectedCase wrongRole 'Invalid shuffled Guest profile.'
    Test-InfectedCase emptyReader 'Invalid shuffled Guest profile.'
    Test-InfectedCase otherGuest 'Changed shuffled guest identity.'
    Test-InfectedCase missingGuest 'Missing shuffled guest identity.'
    foreach ($case in 'sameReader','wrongWriter') { Test-InfectedCase $case 'Expected the restarted guest' }
    foreach ($case in 'readerError','otherSummary','staleSummary') { Test-InfectedCase $case 'Unclean shuffled Guest shutdown.' }
    Test-InfectedCase noFinal 'Unclean shuffled Guest shutdown.'
    Test-InfectedCase missingDefault '' Guest $false
    Test-InfectedCase handsLaunch 'Expected synthetic hands launch.' Guest $false
    Test-InfectedCase lateNative 'Invalid Infected Starter order' Guest $false
    Test-InfectedCase drops 'Expected eight distinct host drops.'
    Test-InfectedCase ticket 'Guest failed to replace the original ticket.'
    foreach ($case in 'already','string','extraNative','wrongDecision','weather','wrongLevel','habsMarker') {
        Test-InfectedCase $case 'Invalid Infected Starter'
    }
    Write-Host 'PASS Infected Starter settings, fresh return, Habs transition, source checks and eight-drop failures.'
} finally {
    foreach ($key in $prior.Keys) {
        if ($null -eq $prior[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    }
    $target = Get-Item -LiteralPath $fixture
    if ($target.Parent.FullName -ne $base.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected synthetic install.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
