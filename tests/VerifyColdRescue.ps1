# GuestRestart runs ColdReturnProof first for shutdown, profile, startup timing and equipment.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateCount(3,3)][IO.FileInfo[]]$Logs,[guid]$Profile,[switch]$Late,[switch]$Departure)
$ErrorActionPreference = 'Stop'
$parkedState = if ($Departure) { ' leaving=True' } else { '' }
$replayState = if ($Departure) { ' leaving=True departures=1 repeated=True' } else { '' }
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$level = 'extref://footlong.base/FLevel_Bunker3_Warehouses'
$selector = '^\[(?:Rescue|ColdRescue|Release)\]|^\[Campaign\] (?:Applying host route |Facility Shuffle order=|Generated seed=|PASS locked press rejected)|^\[Facility\] Beginning level generation |^\[CardTrial\] (?:Rejected |PASS )|^Keeping disconnected avatar |^\[Rejoin\] (?:fresh process |PASS quitting original |Restored guest position |PASS preserved guest damage )'
if ($Late) { $selector += '|^\[Rejoin\] Restored private gear |^\[Disconnect\] (Restored personal|Dropped wearable)' }
for ($i=0; $i -lt 3; $i++) {
    $role = if ($i) { 'Guest' } else { 'Host' }
    $text = @(Get-Content -LiteralPath $Logs[$i].FullName)
    $paths = @($text -cmatch '^\[Recomp\] user data folder ')
    if ($paths.Count -ne 1 -or $paths[0] -cnotmatch 'profiles[\\/]([0-9a-fA-F-]{36})$') {
        throw "Invalid cold rescue profile path $i."
    }
    $id = [guid]::ParseExact($Matches[1],'D')
    if (!$i -and !$PSBoundParameters.ContainsKey('Profile')) { $Profile = $id }
    $expected = [IO.Path]::GetFullPath("$lab/Pair$role/profiles/$id")
    if ($id -eq [guid]::Empty -or ($id -eq $Profile) -ne ($i -lt 2) -or
        $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $expected" -or
        $text -match '^\[(?:Error|Fatal)\s*:\s*Facility Shuffle\]' -or
        @($text -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.16\.0\]$').Count -ne 1) {
        throw "Invalid cold rescue installation or profile $i."
    }
    $lines = @($text -creplace '^\[Info\s*:\s*Multiplayer by LionManOfGod\] ','')
    $events = @($lines -cmatch $selector)
    $start = if ($i -eq 2) { 'Rejoin' } else { 'Hub' }
    $at = 0
    if ($events[$at++] -cne "[Rescue] $start role=$role local=1" -or
        ($i -and $events[$at++] -cne '[Campaign] Applying host route 1073741825') -or
        $events[$at++] -cne '[Campaign] Facility Shuffle order=2,0,4,3,1,5' -or
        $events[$at++] -cnotmatch ('^' + [regex]::Escape("[Facility] Beginning level generation of $level and seed 1630029881. Weather is ") + '\S+$') -or
        $events[$at++] -cne "[Rescue] Layout role=$role local=1 eligible=True effective=1") {
        throw "Invalid cold rescue route or decision $i."
    }
    $placement = $events[$at++]
    $generated = $events[$at++]
    if ($placement -cnotmatch "^\[Rescue\] Generated role=$role local=1 rooms=1 locks=[1-9]\d* position=(-?\d+,){3}-?\d+$" -or
        $generated -cnotmatch ('^' + [regex]::Escape("[Campaign] Generated seed=313005738 level=$level ") + 'rooms=[1-9]\d* layout=(?!00000000)[0-9A-F]{8}$')) {
        throw "Invalid cold rescue placement $i."
    }
    if (!$i) {
        $guestPlacement = $placement.Replace('role=Host','role=Guest')
        $layout = $generated
    } elseif ($placement -cne $guestPlacement -or $generated -cne $layout) {
        throw "Cold rescue generation differs on guest $i."
    }
    if ($i -eq 2) {
        $outcome = if ($Late) { 'eight drop receipts' } else { 'retained equipment' }
        if ($lines -cmatch '^\[CardTrial\]|^\[Campaign\] Guest selected door ' -or
            $events[$at++] -cne '[Rejoin] Restored guest position and health.' -or
            ($Late -and $events[$at++] -cne '[Rejoin] Restored private gear count=0 loose=0') -or
            $events[$at++] -cne "[ColdRescue] PASS replay $identity closed=True locked=False freed=True snapshots=2 releases=1 opens=0 local=1$replayState" -or
            $events[$at++] -cne "[Rejoin] PASS preserved guest damage and $outcome." -or
            $at -ne $events.Count) { throw 'Invalid cold rescue reader proof.' }
        continue
    }
    if ($events[$at++] -cnotmatch '^\[Campaign\] PASS locked press rejected and unlocked door=(\d+)$') {
        throw 'Missing ordinary door control.'
    }
    $otherDoor = [int]$Matches[1]
    if ($events[$at++] -cnotmatch '^\[Release\] Ready door=(0|[1-9]\d*) reader=(0|[1-9]\d*) local=1$') {
        throw 'Missing cold rescue entrance.'
    }
    $door = [int]$Matches[1]
    $reader = [int]$Matches[2]
    if ($door -ge 200 -or $reader -ge 128 -or $otherDoor -eq $door -or $otherDoor -ge 200 -or
        $events[$at++] -cne '[CardTrial] Rejected L0 and retained grip' -or
        (!$i -and $events[$at++] -cne '[CardTrial] PASS downed guest blocked with valid held card') -or
        $events[$at++] -cne '[CardTrial] PASS guest keycard rejected then accepted once' -or
        $events[$at++] -cnotmatch "^\[Release\] Accepted door=$door reader=$reader card=([1-9]\d*)$") {
        throw "Invalid cold rescue card probe $i."
    }
    $card = [uint32]$Matches[1]
    $key = "door=$door reader=$reader card=$card"
    $flag = if ($i) { 1 } else { 2 }
    if ($events[$at++] -cnotmatch "^\[Release\] PASS $key control=(-1|0|[1-9]\d*) opens=1 local=$flag$" -or [int]$Matches[1] -gt 255) {
        throw "Invalid cold rescue opening $i."
    }
    if (!$i) {
        $identity = $key
        $control = $Matches[1]
        $ordinary = $otherDoor
        if ($events[$at++] -cne 'Keeping disconnected avatar in level.' -or
            $events[$at++] -cne "[ColdRescue] PASS parked $identity closed=True locked=False freed=True closeCalls=1 local=2$parkedState") {
            throw 'Missing host closure while parked.'
        }
        if ($Late) {
            $seeds = [Collections.Generic.HashSet[int]]::new()
            foreach ($n in 1..8) {
                if ($events[$at++] -cnotmatch '^\[Disconnect\] (?:Restored personal|Dropped wearable).* seed=(-?\d+)(?: |$)' -or
                    !$seeds.Add([int]$Matches[1])) { throw 'Expected eight distinct drops after rescue closure.' }
            }
        }
        if ($events[$at++] -cnotmatch '^\[Rejoin\] fresh process gapMs=(\d+) routes=1$' -or
            [long]$Matches[1] -lt 3000 -or ([long]$Matches[1] -ge 30000) -ne $Late.IsPresent) {
            throw 'Invalid cold rescue return timing after closure.'
        }
    } elseif ($key -cne $identity -or $control -cne $Matches[1] -or $ordinary -ne $otherDoor -or
        $events[$at++] -cne '[Rejoin] PASS quitting original guest.') {
        throw 'Cold rescue guest differs from host.'
    }
    if ($at -ne $events.Count) { throw "Extra cold rescue markers $i." }
}
$orders = "$lab/PairHost/profiles/$Profile/coop/slot-1/WorkOrders.json.gz"
$stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($orders),[IO.Compression.CompressionMode]::Decompress)
$json = [IO.StreamReader]::new($stream)
try { $data = ($json.ReadToEnd() | ConvertFrom-Json).Data } finally { $json.Dispose() }
$key = 'extref://footlong.base/FacilityFlag/CannedMeat'
if ($null -eq $data.CoopFlags) { throw 'Missing saved cold rescue flags.' }
$entry = $data.CoopFlags.PSObject.Properties[$key]
if (!$entry -or $entry.Name -cne $key -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or
    $entry.Value -ne 2) { throw 'Invalid saved cold rescue flag.' }
if ($Departure) { Write-Host "PASS cold rescue $identity after host closure and one replayed departure." }
else { Write-Host "PASS cold rescue $identity after host closure and fresh guest release." }
