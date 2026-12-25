# The rescued role starts at 2. Only the host's flag controls room placement.
[CmdletBinding()]
param(
    [ValidateSet('Guest','Host','Release','Mixed')][string]$RescuedRole,
    [switch]$Mixed,
    [ValidateSet(313005738,313005872)][int]$Seed = 313005738
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid rescue installation. Expected the game beside ModDev.'
}
$roots = @(Get-SoloRoots -InstallRoot $install)
$cases = @('Guest','Host')
if ($Mixed -and $RescuedRole) { throw 'Invalid rescue selection. Choose -Mixed or a focused -RescuedRole.' }
if ($Mixed) { $cases = @('Mixed','Host') }
if ($RescuedRole) { $cases = @(@('Guest','Host','Release','Mixed') -eq $RescuedRole) }
$level = 'extref://footlong.base/FLevel_Bunker3_Warehouses'
$route = if ($Seed -eq 313005738) { '2,0,4,3,1,5' } else { '2,0,1,4,3,5' }
$levelSeed = if ($Seed -eq 313005738) { 1630029881 } else { 165649523 }

$names = if ($Seed -eq 313005738) { 'Warehouses -> Upper Reach -> Stilts -> Habs -> Offices -> Bridge' }
         else { 'Warehouses -> Upper Reach -> Offices -> Stilts -> Habs -> Bridge' }

function Get-RescueLogs([string]$Role) {
    $dir = "$project/build/lab/Pair$Role/logs"
    if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File }
}

# A mixed run holds guest confirmation, then exercises the subscribed native
# callback. Only the host initiates departure. Both peers must confirm it.
function Read-MixedObservation([string]$Role,[string[]]$Lines) {
    $events = @($Lines -match '^\[(MixedRescue\]|Release\] (Accepted|PASS))')
    $guest = $Role -ceq 'Guest'
    if ($events.Count -ne (5 + [int]$guest) -or $events[0] -cnotmatch '^\[Release\] Accepted ' -or
        $events[-4] -cnotmatch '^\[Release\] PASS ' -or
        $events[-3] -cne "[MixedRescue] Start role=$Role local=2 freed=True alive=True leaving=False talk=True callback=$guest") {
        throw "Invalid rescue observation order or callback for $Role."
    }
    if ($guest) {
        if ($events[1] -cnotmatch '^\[MixedRescue\] Held ms=([1-9]\d{3}) snapshots=([1-9]\d{0,8}) local=2 talk=False freed=False$' -or
            [int]$Matches[1] -lt 1600 -or [int]$Matches[2] -lt 2) {
            throw 'Invalid rescue guest confirmation hold.'
        }
        Write-Host "Delayed guest confirmation $($Matches[1]) ms across $($Matches[2]) snapshots."
    }
    if ($events[-2] -cne "[MixedRescue] Departure role=$Role requested=$(!$guest) confirmed=True") {
        throw "Invalid rescue departure confirmation for $Role."
    }
    if ($events[-1] -cnotmatch "^\[MixedRescue\] Final role=$Role ms=(1[1-9]\d{3}) local=2 alive=(True|False) leaving=(True|False) everLeft=True callback=$guest immediate=False$") {
        throw "Invalid rescue departure observation for $Role."
    }
    if (!$guest -and [int]$Matches[1] -lt 12600) { throw 'Invalid rescue host observation time.' }
    "alive=$($Matches[2]) leaving=$($Matches[3]) everLeft=True immediate=False"
}

function Read-ReleaseProof([string]$Role,[string[]]$Lines,[int]$Initial) {
    $events = @($Lines -match '^\[(Release|Campaign\] (Generated |PASS locked press)|CardTrial\] (Rejected|PASS))')
    $server = $Role -ceq 'Host'
    $expected = if ($server) { 8 } else { 7 }
    if ($events.Count -ne $expected -or $events[0] -cnotmatch '^\[Campaign\] Generated ' -or
        $events[1] -cnotmatch '^\[Campaign\] PASS locked press rejected and unlocked door=(0|[1-9][0-9]{0,2})$') {
        throw "Invalid rescue door trial for $Role."
    }
    $ordinary = [int]$Matches[1]
    if ($events[2] -cnotmatch "^\[Release\] Ready door=(0|[1-9][0-9]{0,2}) reader=(0|[1-9][0-9]{0,2}) local=$Initial$") {
        throw "Invalid rescue reader for $Role."
    }
    $door = [int]$Matches[1]
    $reader = [int]$Matches[2]
    if ($ordinary -ge 200 -or $door -eq $ordinary -or $door -ge 200 -or $reader -ge 128 -or
        $events[3] -cne '[CardTrial] Rejected L0 and retained grip' -or
        ($server -and $events[4] -cne '[CardTrial] PASS downed guest blocked with valid held card') -or
        $events[-3] -cne '[CardTrial] PASS guest keycard rejected then accepted once') {
        throw "Invalid rescue card controls for $Role."
    }
    if ($events[-2] -cnotmatch "^\[Release\] Accepted door=$door reader=$reader card=([1-9][0-9]{0,9})$" -or
        [long]$Matches[1] -gt [uint32]::MaxValue) { throw "Invalid rescue card identity for $Role." }
    $card = $Matches[1]
    $local = if ($server) { 2 } else { $Initial }
    if ($events[-1] -cnotmatch "^\[Release\] PASS door=$door reader=$reader card=$card control=(-1|0|[1-9][0-9]{0,2}) opens=1 local=$local$" -or
        [int]$Matches[1] -gt 255) { throw "Invalid rescue release proof for $Role." }
    "ordinary=$ordinary door=$door reader=$reader card=$card control=$($Matches[1])"
}

function Confirm-ReleaseCheckpoint([string]$Profile) {
    $file = "$Profile/coop/slot-1/WorkOrders.json.gz"
    try {
        $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
        $inputJson = [IO.StreamReader]::new($gzip)
        try { $data = ($inputJson.ReadToEnd() | ConvertFrom-Json).Data } finally { $inputJson.Dispose() }
    } catch { throw "Invalid rescue checkpoint. $($_.Exception.Message)" }
    $key = 'extref://footlong.base/FacilityFlag/CannedMeat'
    if ($null -eq $data.CoopFlags) { throw 'Invalid rescue flag dictionary.' }
    $entry = $data.CoopFlags.PSObject.Properties[$key]
    if (!$entry -or $entry.Name -cne $key -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or
        $entry.Value -ne 2) { throw 'Invalid rescue saved release flag.' }
}

function Read-RescueProof([string]$Role,[string]$Rescued,[string]$Profile,[hashtable]$Previous) {
    $logs = @(Get-RescueLogs $Role | Where-Object { !$Previous.ContainsKey($_.FullName) })
    if ($logs.Count -ne 1) { throw "Invalid rescue log count for $Role." }
    $path = $logs[0].FullName
    $report = "$path.summary.txt"
    if (!(Test-Path -LiteralPath $report -PathType Leaf)) { throw "Invalid rescue summary for $Role." }
    $status = @(Get-Content -LiteralPath $report -TotalCount 3)
    if ($status.Count -ne 3 -or $status[0] -ne $path -or
        $status[1] -cne 'exceptions: 0 (0 distinct)' -or $status[2] -cne 'no crash') {
        throw "Invalid rescue shutdown for $Role."
    }
    $lines = @(Get-Content -LiteralPath $path)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $Profile" -or
        ($lines -match '^\[(Error|Fatal)\s*:\s*(Multiplayer by LionManOfGod|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid rescue profile or plugin failure for $Role."
    }
    $flag = if ($Rescued -eq $Role -or ($Rescued -eq 'Mixed' -and $Role -eq 'Guest')) { 2 } else { 1 }
    $eligible = $Rescued -in 'Guest','Release','Mixed'
    $effective = if ($eligible) { 1 } else { 2 }
    $shuffle = @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle |^\[Info\s*:\s*Facility Shuffle\] (Facility Shuffle ready|Seed )|^\[Campaign\] Applying host route ')
    if ($shuffle.Count -ne (3 + [int]($Role -eq 'Guest')) -or
        $shuffle[0] -cnotmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.16\.0\]$' -or
        $shuffle[1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$' -or
        ($Role -eq 'Guest' -and $shuffle[2] -cne '[Campaign] Applying host route 1073741825') -or
        $shuffle[-1] -cnotmatch ('^\[Info\s*:\s*Facility Shuffle\] Seed ' + $Seed + ': ' + $names + '$')) {
        throw "Invalid rescue shuffle selection for $Role."
    }
    $weather = if ($Seed -eq 313005738) { 'extref://footlong\.base/FacilityWeather/FW_Confetti' }
               else { 'extref://(?:/|footlong\.base/FacilityWeather/FW_\w+)' }
    $proof = @($lines -cmatch '^\[(Rescue|Office|Starter)\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
    $prefix = "[Rescue] Generated role=$Role local=$flag "
    if ($proof.Count -ne 6 -or
        $proof[0] -cne "[Rescue] Hub role=$Role local=$flag" -or
        $proof[1] -cne "[Campaign] Facility Shuffle order=$route" -or
        [array]::IndexOf($lines,$paths[0]) -ge [array]::IndexOf($lines,$proof[0]) -or
        [array]::IndexOf($lines,$shuffle[1]) -ge [array]::IndexOf($lines,$proof[0]) -or
        [array]::IndexOf($lines,$proof[0]) -ge [array]::IndexOf($lines,$shuffle[2]) -or
        [array]::IndexOf($lines,$shuffle[-1]) -ge [array]::IndexOf($lines,$proof[1]) -or
        $proof[2] -cnotmatch ('^' + [regex]::Escape("[Facility] Beginning level generation of $level and seed $levelSeed. Weather is ") + $weather + '$') -or
        $proof[3] -cne "[Rescue] Layout role=$Role local=$flag eligible=$eligible effective=$effective" -or
        !$proof[4].StartsWith($prefix)) {
        throw "Invalid rescue markers or order for $Role."
    }
    $native = 'Room profile: extref://footlong.base/Room_Bunker_CannedMeat'
    if (@($lines -ceq $native).Count -ne [int]$eligible -or ($eligible -and (
        [array]::IndexOf($lines,$native) -le [array]::IndexOf($lines,$proof[3]) -or
        [array]::IndexOf($lines,$native) -ge [array]::IndexOf($lines,$proof[4])))) {
        throw "Invalid rescue native room for $Role."
    }
    $placement = $proof[4].Substring($prefix.Length)
    if (($eligible -and $placement -cnotmatch '^rooms=1 locks=[1-9][0-9]* position=(-?[0-9]+,){3}-?[0-9]+$') -or
        (!$eligible -and $placement -cne 'rooms=0 locks=0 position=none')) {
        throw "Invalid rescue placement for $Role."
    }
    $generated = [regex]::Escape("[Campaign] Generated seed=$Seed level=$level ")
    if ($proof[5] -cnotmatch ('^' + $generated + 'rooms=([1-9][0-9]*) layout=([0-9A-F]{8})$') -or
        $Matches[2] -eq '00000000') { throw "Invalid rescue generation for $Role." }
    $result = [pscustomobject]@{ Placement=$placement; Rooms=$Matches[1]; Layout=$Matches[2]; Generation=$proof[2]; Release=$null; Departure=$null }
    if ($Rescued -eq 'Mixed') { $result.Departure = Read-MixedObservation $Role $lines }
    elseif ($lines -match '^\[MixedRescue\]') { throw "Invalid rescue observation outside the mixed trial for $Role." }
    if ($Rescued -in 'Release','Mixed') { $result.Release = Read-ReleaseProof $Role $lines $flag }
    elseif ($lines -match '^\[Release\]') { throw "Invalid rescue release outside trial for $Role." }
    $result
}

$prior = @{}
$results = @{}
$plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
try {
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
            $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
            $prior[$entry.Name] = $entry.Value
            [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
        }
    }
    Invoke-SoloGuard -Roots $roots -Action {
        foreach ($rescued in $cases) {
            $id = [guid]::NewGuid()
            $profiles = @{}
            $previous = @{}
            foreach ($side in 'Host','Guest') {
                $profiles[$side] = [IO.Path]::GetFullPath("$project/build/lab/Pair$side/profiles/$id")
                if (Test-Path -LiteralPath $profiles[$side]) { throw 'Invalid rescue profile reuse.' }
                foreach ($log in Get-RescueLogs $side) { $previous[$log.FullName] = $true }
            }
            $env:RETUBED_COOP_TRIAL_SEED = "$Seed"
            $env:RETUBED_COOP_TRIAL_RESCUE_ROOM = $rescued.ToLowerInvariant()
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $id
            $leader = Read-RescueProof Host $rescued $profiles.Host $previous
            $peer = Read-RescueProof Guest $rescued $profiles.Guest $previous
            if ($leader.Placement -cne $peer.Placement -or $leader.Rooms -cne $peer.Rooms -or
                $leader.Layout -cne $peer.Layout -or $leader.Generation -cne $peer.Generation) { throw 'Invalid rescue layout agreement.' }
            if ($rescued -in 'Release','Mixed') {
                if (!$leader.Release -or $leader.Release -cne $peer.Release) { throw 'Invalid rescue paired door evidence.' }
                Confirm-ReleaseCheckpoint $profiles.Host
                if ($rescued -eq 'Mixed') {
                    Write-Host "Canned Meat departure Host $($leader.Departure)"
                    Write-Host "Canned Meat departure Guest $($peer.Departure)"
                    Write-Host 'Verified host-requested departure on both peers.'
                }
                Write-Host "Verified rescue release $($leader.Release)"
            }
            $results[$rescued] = $leader
        }
    }
    if ($cases.Count -eq 2 -and ($results[$cases[0]].Layout -ceq $results.Host.Layout -or
        $results[$cases[0]].Generation -cne $results.Host.Generation)) {
        throw 'Invalid rescue comparison. Expected identical level settings and different layouts.'
    }
    foreach ($rescued in $cases) {
        Write-Host "Warehouses total=$($results[$rescued].Rooms) rescue $($results[$rescued].Placement)"
        Write-Host "PASS rescue $rescued seed=$Seed layout=$($results[$rescued].Layout)"
    }
    if ($cases.Count -eq 2) { Write-Host 'PASS rescue eligibility changed the Warehouses layout.' }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_RESCUE_ROOM','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
