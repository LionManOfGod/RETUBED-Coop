# Exercise only the rescue-specific verifier. ColdReturnEvidence covers process
# timing, shutdown and the exact native weapon and wearable records separately.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'cold-rescue-' + [guid]::NewGuid().ToString('N')
$root = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$original = [guid]::NewGuid()
$fresh = [guid]::NewGuid()
$key = 'extref://footlong.base/FacilityFlag/CannedMeat'
$info = '[Info   :Multiplayer by LionManOfGod]'
$identity = 'door=34 reader=4 card=69'
$parked = "[ColdRescue] PASS parked $identity closed=True locked=False freed=True closeCalls=1 local=2"
$replay = "[ColdRescue] PASS replay $identity closed=True locked=False freed=True snapshots=2 releases=1 opens=0 local=1"
$drops = @(
    '[Disconnect] Restored personal M1911A1_7rd_Magazine seed=21 chamber= rounds=5 mounts='
    '[Disconnect] Restored personal M1911A1 seed=-12 chamber=3029506943 rounds=3 mounts=1'
    '[Disconnect] Restored personal M1911A1_7rd_Magazine seed=22 chamber= rounds=2 mounts='
    '[Disconnect] Restored personal MetalContainer_Small seed=-23 chamber= rounds= mounts='
    '[Disconnect] Dropped wearable slot=0 item=SosigHeadwear_HardHat seed=24'
    '[Disconnect] Dropped wearable slot=2 item=OperatorLightRig seed=-25'
    '[Disconnect] Dropped wearable slot=3 item=Belt_Tac_Rookie seed=26'
    '[Disconnect] Dropped wearable slot=4 item=SosigBackpack_Bandito seed=27'
)

function Save-RescueCheckpoint($Flags) {
    $stream = [IO.Compression.GZipStream]::new([IO.File]::Create($orders),[IO.Compression.CompressionMode]::Compress)
    $json = [IO.StreamWriter]::new($stream)
    try { $json.Write((@{ Data=@{ CoopFlags=$Flags } } | ConvertTo-Json -Depth 5 -Compress)) }
    finally { $json.Dispose() }
}

function New-RescueSample([int]$Index,[switch]$Late) {
    $role = if ($Index) { 'Guest' } else { 'Host' }
    $flag = if ($Index) { 1 } else { 2 }
    $profile = if ($Index -eq 2) { $fresh } else { $original }
    $source = if ($Index -eq 2) { 'Rejoin' } else { 'Hub' }
    $folder = [IO.Path]::GetFullPath("$root/build/lab/Pair$role/profiles/$profile")
    "[Recomp] user data folder (-recomp-userdata): $folder"
    '[Info   :   BepInEx] Loading [Facility Shuffle 1.16.0]'
    "[Rescue] $source role=$role local=1"
    if ($Index) { '[Campaign] Applying host route 1073741825' }
    '[Campaign] Facility Shuffle order=2,0,4,3,1,5'
    '[Facility] Beginning level generation of extref://footlong.base/FLevel_Bunker3_Warehouses and seed 1630029881. Weather is extref://footlong.base/FacilityWeather/FW_Confetti'
    "[Rescue] Layout role=$role local=1 eligible=True effective=1"
    "[Rescue] Generated role=$role local=1 rooms=1 locks=1 position=9,-4,-2,0"
    '[Campaign] Generated seed=313005738 level=extref://footlong.base/FLevel_Bunker3_Warehouses rooms=30 layout=4B9F09C3'
    if ($Index -eq 2) {
        "$info [Rejoin] Restored guest position and health."
        if ($Late) { '[Rejoin] Restored private gear count=0 loose=0' }
        $replay
        if ($Late) { "$info [Rejoin] PASS preserved guest damage and eight drop receipts." }
        else { "$info [Rejoin] PASS preserved guest damage and retained equipment." }
        return
    }
    '[Campaign] PASS locked press rejected and unlocked door=0'
    '[Release] Ready door=34 reader=4 local=1'
    '[CardTrial] Rejected L0 and retained grip'
    if (!$Index) { '[CardTrial] PASS downed guest blocked with valid held card' }
    '[CardTrial] PASS guest keycard rejected then accepted once'
    "[Release] Accepted $identity"
    "[Release] PASS $identity control=0 opens=1 local=$flag"
    if ($Index) {
        "$info [Rejoin] PASS quitting original guest."
    } else {
        "$info Keeping disconnected avatar in level."
        $parked
        if ($Late) { $drops }
        $gap = if ($Late) { 42991 } else { 29999 }
        "$info [Rejoin] fresh process gapMs=$gap routes=1"
    }
}

function Test-RescueEvidence {
    param([string]$Reject,[int]$Index=-1,[string[]]$Change,[switch]$Late,[switch]$Archive,
        [guid]$Profile=$original,[switch]$OtherMode,[switch]$Departure,[switch]$WrongDeparture)
    for ($i=0; $i -lt 3; $i++) {
        $lines = if ($i -eq $Index) { $Change } elseif ($Late) { $delayed[$i] } else { $early[$i] }
        if ($Departure -and $i -ne $Index) {
            $lines = $lines -creplace [regex]::Escape($parked),"$parked leaving=True"
            $lines = $lines -creplace [regex]::Escape($replay),"$replay leaving=True departures=1 repeated=True"
        }
        [IO.File]::WriteAllLines($logs[$i].FullName,[string[]]$lines)
    }
    $options = @{ Logs=$logs; Late=($Late.IsPresent -ne $OtherMode.IsPresent) }
    $options.Departure = ($Departure.IsPresent -ne $WrongDeparture.IsPresent)
    if (!$Archive) { $options.Profile = $Profile }
    try { $output = [string[]]@(& "$tests/VerifyColdRescue.ps1" @options 6>&1) }
    catch {
        if (!$Reject -or $_.Exception.Message -cnotmatch '^(Invalid (cold|saved cold) rescue|Missing (ordinary door|cold rescue|host closure|saved cold rescue)|Cold rescue (guest|generation) differs|Expected eight distinct drops|Extra cold rescue markers)') { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid cold rescue evidence for $Reject." }
    $ending = if ($Departure) { 'one replayed departure' } else { 'fresh guest release' }
    if ($output.Count -ne 1 -or $output[0] -cne "PASS cold rescue $identity after host closure and $ending.") {
        throw "Missing cold rescue proof ($output)."
    }
}

function Test-RescueMutation([int]$Index,[string]$From,[string]$To,[switch]$Late) {
    $before = if ($Late) { $delayed[$Index] } else { $early[$Index] }
    $after = $before -creplace [regex]::Escape($From),$To
    if (($after -join '|') -ceq ($before -join '|')) { throw "No sample contains $From on peer $Index." }
    Test-RescueEvidence "$From to $To" $Index $after -Late:$Late
}

try {
    $tests = [IO.Directory]::CreateDirectory("$root/tests").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/VerifyColdRescue.ps1" -Destination $tests
    $slot = [IO.Directory]::CreateDirectory("$root/build/lab/PairHost/profiles/$original/coop/slot-1").FullName
    $orders = Join-Path $slot 'WorkOrders.json.gz'
    Save-RescueCheckpoint @{ $key=2 }
    $logs = @(foreach ($i in 0..2) { New-Item -ItemType File -Path "$root/peer$i.log" })
    $early = @()
    $delayed = @()
    foreach ($i in 0..2) {
        $early += ,@(New-RescueSample $i)
        $delayed += ,@(New-RescueSample $i -Late)
    }
    Test-RescueEvidence
    Test-RescueEvidence -Late -Archive
    Test-RescueEvidence -Departure
    Test-RescueEvidence -Late -Archive -Departure
    Test-RescueEvidence 'ordinary marked as departure' -WrongDeparture
    Test-RescueEvidence 'departure marked as ordinary' -WrongDeparture -Departure
    Test-RescueEvidence 'missing host intent' 0 $early[0] -Departure
    Test-RescueEvidence 'missing guest departure' 2 $delayed[2] -Late -Departure
    foreach ($suffix in 'leaving=False departures=1 repeated=True','leaving=True departures=0 repeated=True',
        'leaving=True departures=2 repeated=True','leaving=True departures=1 repeated=False') {
        $invalid = $early[2] -creplace [regex]::Escape($replay),"$replay $suffix"
        Test-RescueEvidence $suffix 2 $invalid -Departure
    }
    Test-RescueEvidence -Index 0 -Change ($early[0] -replace 'gapMs=29999','gapMs=3000')
    Test-RescueEvidence -Late -Index 0 -Change ($delayed[0] -replace 'gapMs=42991','gapMs=30000')
    Test-RescueEvidence 'late as retained' -Late -OtherMode
    Test-RescueEvidence 'retained as late' -OtherMode
    Test-RescueEvidence 'wrong current profile' -Profile $fresh
    Test-RescueMutation 1 "$original" "$fresh"
    Test-RescueMutation 2 "$fresh" "$original"
    Test-RescueMutation 0 'PairHost' 'PairGuest'
    Test-RescueMutation 2 '1.16.0' '1.11.0'
    Test-RescueEvidence 'plugin error' 1 ($early[1] + '[Error  :Facility Shuffle] failed')
    foreach ($i in 0..2) {
        # Every selected event must be unique and present, including each of the eight transfers.
        foreach ($event in $delayed[$i]) {
            Test-RescueEvidence "missing $event" $i ($delayed[$i] -cne $event) -Late
            Test-RescueEvidence "duplicate $event" $i ($delayed[$i] + $event) -Late
        }
    }
    Test-RescueMutation 2 'Rejoin role=' 'Hub role='
    Test-RescueMutation 1 'role=Guest' 'role=Host'
    Test-RescueMutation 2 '1073741825' '1'
    Test-RescueMutation 0 '2,0,4,3,1,5' '2,0,1,4,3,5'
    Test-RescueMutation 2 '1630029881' '1630029882'
    Test-RescueMutation 2 'eligible=True' 'eligible=False'
    Test-RescueMutation 2 'effective=1' 'effective=2'
    Test-RescueMutation 1 'rooms=1 locks=1' 'rooms=1 locks=0'
    Test-RescueMutation 1 'position=9' 'position=8'
    Test-RescueMutation 2 '4B9F09C3' '4B9F09C4'
    Test-RescueMutation 0 '4B9F09C3' '00000000'
    Test-RescueMutation 0 'door=0' 'door=34'
    Test-RescueMutation 1 'door=0' 'door=1'
    Test-RescueMutation 0 'door=34' 'door=200'
    Test-RescueMutation 0 'reader=4' 'reader=128'
    Test-RescueMutation 0 'card=69' 'card=0'
    Test-RescueMutation 1 'card=69' 'card=70'
    Test-RescueMutation 1 'control=0' 'control=-1'
    Test-RescueMutation 0 'control=0' 'control=256'
    Test-RescueMutation 1 'opens=1' 'opens=2'
    Test-RescueMutation 0 'closeCalls=1' 'closeCalls=0'
    Test-RescueMutation 0 'routes=1' 'routes=2'
    Test-RescueMutation 0 '29999' '2999'
    Test-RescueMutation 0 '29999' '30000'
    Test-RescueMutation 0 '42991' '29999' -Late
    Test-RescueMutation 0 'seed=27' 'seed=26' -Late
    $beforeClose = @($delayed[0] -cne $drops[0]) -creplace [regex]::Escape($parked),($drops[0]+[char]10+$parked)
    Test-RescueEvidence 'drop before closure' 0 $beforeClose -Late
    Test-RescueEvidence 'drop after reconnect' 0 (@($delayed[0] -cne $drops[7]) + $drops[7]) -Late
    Test-RescueEvidence 'reader pressed button' 2 ($early[2] + '[Campaign] Guest selected door 34 control=0')
    Test-RescueEvidence 'reader used card' 2 ($early[2] + '[CardTrial] Holding 69')
    Test-RescueMutation 2 'reader=4' 'reader=5'
    Test-RescueMutation 2 'closed=True' 'closed=False'
    Test-RescueMutation 2 'locked=False' 'locked=True'
    Test-RescueMutation 2 'freed=True' 'freed=False'
    Test-RescueMutation 2 'snapshots=2' 'snapshots=1'
    Test-RescueMutation 2 'releases=1' 'releases=2'
    Test-RescueMutation 2 'opens=0' 'opens=1'
    Test-RescueMutation 2 'opens=0 local=1' 'opens=0 local=2'
    Test-RescueMutation 2 'loose=0' 'loose=1' -Late
    Test-RescueMutation 2 'eight drop receipts' 'retained equipment' -Late
    Test-RescueMutation 2 'retained equipment' 'eight drop receipts'
    Test-RescueEvidence 'replay after guest success' 2 (@($delayed[2] -cne $replay) + $replay) -Late
    $gear = '[Rejoin] Restored private gear count=0 loose=0'
    $premature = @($delayed[2] -cne $replay) -creplace [regex]::Escape($gear),($replay+[char]10+$gear)
    Test-RescueEvidence 'replay before gear restoration' 2 $premature -Late
    $early[0] = $early[0] -creplace 'control=0','control=-1'
    $early[1] = $early[1] -creplace 'control=0','control=-1'
    Test-RescueEvidence -Archive # A reader may auto-open when both peers agree.
    foreach ($flags in @(@{},@{ $key=1 },@{ $key='2' },@{ $key=2.5 },@{ $key.ToLowerInvariant()=2 })) {
        Save-RescueCheckpoint $flags
        Test-RescueEvidence 'invalid saved progress' -Late
    }
    Save-RescueCheckpoint $null
    Test-RescueEvidence 'missing saved flags'
    Save-RescueCheckpoint @{ $key=2 }
    Test-RescueEvidence -Late
    Write-Host 'PASS synthetic cold rescue release, closure, retained and late replay, and saved progress.'
} finally {
    $target = Get-Item -LiteralPath $root
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic cold rescue path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
