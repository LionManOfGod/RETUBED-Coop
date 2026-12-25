# Fresh shuffled Upper Reach pairs with opposite Starter Meat progress or a paired L0 rescue.
[CmdletBinding()]
param([ValidateSet('Guest','Host','Release')][string]$RescuedRole,[switch]$InspectHubShops)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid Starter Meat installation. Expected the game beside ModDev.'
}
$roots = @(Get-SoloRoots -InstallRoot $install)
$cases = @('Guest','Host')
if ($RescuedRole) { $cases = @(@('Guest','Host','Release') -eq $RescuedRole) }

function Get-StarterLogs([string]$Role) {
    $dir = "$project/build/lab/Pair$Role/logs"
    if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File }
}

# The probe runs before Starter progress is seeded. Actor availability, products and
# Unity instance IDs are local observations, not expected to match the other peer.
function Assert-HubShopProbe([string[]]$Lines,[string]$Role,[string]$Profile,[string]$HubMarker) {
    $events = @($Lines -match '^\[HubShops\]')
    if (!$InspectHubShops) {
        if ($events.Count) { throw "Invalid Starter Meat unrequested shop inventory for $Role." }
        return
    }
    $session = Split-Path -Leaf $Profile
    $prefix = "[HubShops] role=$Role "
    $header = [regex]::Escape($prefix + "session=$session ")
    if ($events.Count -lt 3 -or $events[0] -cnotmatch ('^' + $header +
        'scene=-?\d+ stores=(5) defs=(5) tills=(10) boxes=(\d+) spawners=([1-9]\d*) flagsLoaded=True$') -or
        $events[-1] -cne ($prefix + 'inventory complete') -or
        [array]::IndexOf($Lines,$events[0]) -le [array]::IndexOf($Lines,"[Recomp] user data folder (-recomp-userdata): $Profile") -or
        [array]::IndexOf($Lines,$events[-1]) -ge [array]::IndexOf($Lines,$HubMarker)) {
        throw "Invalid Starter Meat shop session or order for $Role."
    }
    $expected = [ordered]@{ def=[int]$Matches[2]; store=[int]$Matches[1]; spawner=[int]$Matches[5];
        till=[int]$Matches[3]; box=[int]$Matches[4] }
    $state = 'self=(?:True|False) hierarchy=(?:True|False) enabled=(?:True|False)'
    $patterns = @{
        def = '^def=(\S+) instances=(\d+) flag=\S+ raw=(?:none|unknown|absent|-?\d+) initial=(?:none|-?\d+)$'
        store = '^store=(-?\d+) def=(\S*) ' + $state + ' reset=\S* merchant=\S+ identity=\S* actor=\S+ listed=-?\d+ bound=\d+ tills=\d+$'
        spawner = '^spawner=(-?\d+) identity=\S* parent=\S+ ' + $state + ' registered=(?:True|False) actor=\S+ actorActive=(?:True|False)$'
        till = '^till=(-?\d+) type=.+ store=\S+ parent=\S+ ' + $state + '$'
        box = '^box=(-?\d+) store=\S+ parent=\S+ ' + $state + ' product=.* quantity=-?\d+ purchasable=(?:True|False) purchased=(?:True|False)$'
    }
    $stores = 'Store_Starter','StoreHub_1_PocketMeat','StoreHub_2_FashionMeat','StoreHub_3_HoardingMeat','StoreHub_4_FestiveMeat'
    $mapping = @{}
    foreach ($index in 0..4) {
        $merchant = if (!$index) { 'StarterMeat' } else { $stores[$index].Split('_')[-1] }
        $mapping["extref://footlong.base/Store/$($stores[$index])"] = if ($index -eq 4) { 'none' }
            else { "extref://footlong.base/FacilityFlag/FoundMerchant_$($index)_$merchant" }
    }
    $definitions = @{}
    $seen = [Collections.Generic.HashSet[string]]::new()
    $at = 1
    foreach ($kind in $expected.Keys) {
        for ($n=0; $n -lt $expected[$kind]; $n++) {
            if ($at -ge $events.Count-1 -or !$events[$at].StartsWith($prefix) -or
                $events[$at].Substring($prefix.Length) -cnotmatch $patterns[$kind] -or
                !$seen.Add("$kind=$($Matches[1])")) {
                throw "Invalid Starter Meat shop $kind row for $Role."
            }
            if ($kind -eq 'def') {
                $key = $Matches[1]
                $flag = $mapping[$key]
                $values = if ($flag -eq 'none') { 'raw=none initial=none' } else { 'raw=(absent|1) initial=1' }
                if ($key -cnotin $mapping.Keys -or $Matches[2] -ne '1' -or
                    $events[$at] -cnotmatch ([regex]::Escape(" flag=$flag ") + $values + '$')) {
                    throw "Invalid Starter Meat shop flag for $Role."
                }
                $definitions[$key] = 1
            }
            if ($kind -eq 'store' -and $Matches[2] -cin $definitions.Keys) { $definitions[$Matches[2]]-- }
            $at++
        }
    }
    if ($at -ne $events.Count-1 -or @($definitions.Values -ne 0).Count) {
        throw "Invalid Starter Meat shop inventory counts for $Role."
    }
}

function Read-StarterRelease([string]$Role,[string[]]$Lines) {
    $events = @($Lines -match '^\[(Release\]|Campaign\] (Generated |PASS locked press)|CardTrial\])')
    $server = $Role -ceq 'Host'
    $expected = if ($server) { 10 } else { 9 }
    if ($events.Count -ne $expected -or $events[0] -cnotmatch '^\[Campaign\] Generated ' -or
        $events[1] -cnotmatch '^\[Campaign\] PASS locked press rejected and unlocked door=(0|[1-9][0-9]{0,2})$') {
        throw "Invalid Starter Meat door trial for $Role."
    }
    $ordinary = [int]$Matches[1]
    if ($events[2] -cne '[CardTrial] Trying SecCard_L0 on SecLock_L0' -or
        $events[4] -cnotmatch '^\[Release\] Ready door=(0|[1-9][0-9]{0,2}) reader=(0|[1-9][0-9]{0,2}) local=1$') {
        throw "Invalid Starter Meat reader for $Role."
    }
    $door = [int]$Matches[1]
    $reader = [int]$Matches[2]
    if ($ordinary -ge 200 -or $door -eq $ordinary -or $door -ge 200 -or $reader -ge 128 -or
        $events[3] -cnotmatch "^\[CardTrial\] reader=$reader target=\(.+\) pickup=\(.+\) min=\(.+\) max=\(.+\)$" -or
        $events[-3] -cne '[CardTrial] PASS guest L0 keycard accepted once') {
        throw "Invalid Starter Meat card controls for $Role."
    }
    if ($events[-2] -cnotmatch "^\[Release\] Accepted door=$door reader=$reader card=([1-9][0-9]{0,9})$" -or
        [long]$Matches[1] -gt [uint32]::MaxValue) { throw "Invalid Starter Meat card identity for $Role." }
    $card = $Matches[1]
    if ($server) {
        if ($events[5] -cne '[CardTrial] PASS downed guest blocked with valid held card' -or
            $events[6] -cne "[Release] Downed door=$door reader=$reader card=$card locked=True local=1") {
            throw 'Invalid Starter Meat downed guest protection.'
        }
    } elseif ($events[5] -cne "[CardTrial] Holding $card") {
        throw 'Invalid Starter Meat guest card.'
    }
    $local = if ($server) { 2 } else { 1 }
    if ($events[-1] -cnotmatch "^\[Release\] PASS door=$door reader=$reader card=$card control=(-1|0|[1-9][0-9]{0,2}) opens=1 local=$local$" -or
        [int]$Matches[1] -gt 255) { throw "Invalid Starter Meat release proof for $Role." }
    "ordinary=$ordinary door=$door reader=$reader card=$card control=$($Matches[1])"
}

function Confirm-StarterCheckpoint([string]$Profile) {
    $file = "$Profile/coop/slot-1/WorkOrders.json.gz"
    try {
        if ($InspectHubShops) {
            $current = [IO.Path]::GetFullPath($file)
            while ($current) {
                if ([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) {
                    throw 'Unsafe Starter shop checkpoint link.'
                }
                $current = [IO.Path]::GetDirectoryName($current)
            }
        }
        $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
        $inputJson = [IO.StreamReader]::new($gzip)
        try { $record = $inputJson.ReadToEnd() | ConvertFrom-Json } finally { $inputJson.Dispose() }
        $data = $record.Data
    } catch { throw "Invalid Starter Meat checkpoint. $($_.Exception.Message)" }
    $key = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
    if ($null -eq $data.CoopFlags) { throw 'Invalid Starter Meat flag dictionary.' }
    $entry = $data.CoopFlags.PSObject.Properties[$key]
    if (!$entry -or $entry.Name -cne $key -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or
        $entry.Value -ne 2) { throw 'Invalid Starter Meat saved release flag.' }
    if (!$InspectHubShops) { return }
    # Advertise only a slot that CheckShopRestore can consume as its Starter-only checkpoint.
    $merchants = @($data.CoopFlags.PSObject.Properties | Where-Object { $_.Name -match '/(FoundMerchant_|CannedMeat)' })
    if (($record.Version -isnot [int] -and $record.Version -isnot [long]) -or $record.Version -ne 0 -or
        $data.CoopFlags -isnot [pscustomobject] -or $merchants.Count -ne 1 -or
        $data.ObjectiveProgress -isnot [pscustomobject] -or $data.RunningWorkOrdersRefs -isnot [array]) {
        throw 'Invalid Starter Meat shop checkpoint.'
    }
    foreach ($field in 'TransientWorkOrdersProcTemplate','CoopReceipts','CoopRolls') {
        if ($data.$field -isnot [array] -or $data.$field.Length) { throw 'Invalid Starter Meat procedural shop orders.' }
    }
}

function Read-StarterProof([string]$Role,[string]$Rescued,[string]$Profile,[hashtable]$Previous) {
    $logs = @(Get-StarterLogs $Role | Where-Object { !$Previous.ContainsKey($_.FullName) })
    if ($logs.Count -ne 1) { throw "Invalid Starter Meat log count for $Role." }
    $path = $logs[0].FullName
    $report = "$path.summary.txt"
    if (!(Test-Path -LiteralPath $report -PathType Leaf)) { throw "Invalid Starter Meat summary for $Role." }
    $status = @(Get-Content -LiteralPath $report -TotalCount 3)
    if ($status.Count -ne 3 -or $status[0] -ne $path -or
        $status[1] -cne 'exceptions: 0 (0 distinct)' -or $status[2] -cne 'no crash') {
        throw "Invalid Starter Meat shutdown for $Role."
    }
    $lines = @(Get-Content -LiteralPath $path)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $Profile" -or
        ($lines -match '^\[(Error|Fatal)\s*:\s*(Multiplayer by LionManOfGod|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid Starter Meat profile or plugin failure for $Role."
    }
    $flag = if ($Rescued -eq $Role) { 2 } else { 1 }
    $eligible = $Rescued -in 'Guest','Release'
    $effective = if ($eligible) { 1 } else { 2 }
    $level = 'extref://footlong.base/FLevel_Bunker1_UpperReach'
    $route = @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle |^\[Info\s*:\s*Facility Shuffle\] (Facility Shuffle ready|Seed )|^\[Campaign\] Applying host route ')
    if ($route.Count -ne (3 + [int]($Role -eq 'Guest')) -or
        $route[0] -cnotmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.16\.0\]$' -or
        $route[1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$' -or
        ($Role -eq 'Guest' -and $route[2] -cne '[Campaign] Applying host route 1073741825') -or
        $route[-1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Seed -2000510018: Upper Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge$') {
        throw "Invalid Starter Meat shuffle selection for $Role."
    }
    $proof = @($lines -cmatch '^\[(Starter|Rescue|Office)\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
    $prefix = "[Starter] Generated role=$Role local=$flag "
    if ($proof.Count -ne 6 -or
        $proof[0] -cne "[Starter] Hub role=$Role local=$flag" -or
        $proof[1] -cne '[Campaign] Facility Shuffle order=0,3,4,2,1,5' -or
        [array]::IndexOf($lines,$route[-1]) -ge [array]::IndexOf($lines,$proof[1]) -or
        $proof[2] -cne "[Facility] Beginning level generation of $level and seed 1662047190. Weather is extref:///" -or
        $proof[3] -cne "[Starter] Layout role=$Role local=$flag eligible=$eligible effective=$effective" -or
        !$proof[4].StartsWith($prefix)) {
        throw "Invalid Starter Meat markers or order for $Role."
    }
    Assert-HubShopProbe $lines $Role $Profile $proof[0]
    $native = 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat'
    if (@($lines -ceq $native).Count -ne [int]$eligible -or ($eligible -and (
        [array]::IndexOf($lines,$native) -le [array]::IndexOf($lines,$proof[3]) -or
        [array]::IndexOf($lines,$native) -ge [array]::IndexOf($lines,$proof[4])))) {
        throw "Invalid Starter Meat native room for $Role."
    }
    $placement = $proof[4].Substring($prefix.Length)
    if (($eligible -and $placement -cnotmatch '^rooms=1 locks=[1-9][0-9]* position=(-?[0-9]+,){3}-?[0-9]+$') -or
        (!$eligible -and $placement -cne 'rooms=0 locks=0 position=none')) {
        throw "Invalid Starter Meat placement for $Role."
    }
    $generated = [regex]::Escape("[Campaign] Generated seed=-2000510018 level=$level ")
    if ($proof[5] -cnotmatch ('^' + $generated + 'rooms=([1-9][0-9]*) layout=([0-9A-F]{8})$') -or
        $Matches[2] -ceq '00000000') { throw "Invalid Starter Meat generation for $Role." }
    $result = [pscustomobject]@{ Placement=$placement; Rooms=$Matches[1]; Layout=$Matches[2]; Generation=$proof[2]; Release=$null }
    if ($Rescued -eq 'Release') { $result.Release = Read-StarterRelease $Role $lines }
    elseif ($lines -match '^\[Release\]') { throw "Invalid Starter Meat release outside trial for $Role." }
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
                if (Test-Path -LiteralPath $profiles[$side]) { throw 'Invalid Starter Meat profile reuse.' }
                foreach ($log in Get-StarterLogs $side) { $previous[$log.FullName] = $true }
            }
            $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
            $env:RETUBED_COOP_TRIAL_STARTER_ROOM = $rescued.ToLowerInvariant()
            if ($InspectHubShops) { $env:RETUBED_COOP_TRIAL_HUB_SHOPS = $id.ToString() }
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $id
            $leader = Read-StarterProof Host $rescued $profiles.Host $previous
            $peer = Read-StarterProof Guest $rescued $profiles.Guest $previous
            if ($leader.Placement -cne $peer.Placement -or $leader.Rooms -cne $peer.Rooms -or
                $leader.Layout -cne $peer.Layout -or $leader.Generation -cne $peer.Generation) {
                throw 'Invalid Starter Meat layout agreement.'
            }
            if ($rescued -eq 'Release') {
                if (!$leader.Release -or $leader.Release -cne $peer.Release) { throw 'Invalid Starter Meat paired door evidence.' }
                Confirm-StarterCheckpoint $profiles.Host
                if ($InspectHubShops) { $results.Starter = $id.ToString('D') }
                Write-Host "Verified Starter Meat release $($leader.Release)"
            }
            $results[$rescued] = $leader
        }
    }
    if ($cases.Count -eq 2 -and ($results.Guest.Generation -cne $results.Host.Generation -or
        $results.Guest.Layout -ceq $results.Host.Layout)) {
        throw 'Invalid Starter Meat comparison. Expected identical level settings and different layouts.'
    }
    if ($InspectHubShops) { Write-Host "PASS Hub shop inventory for $($cases.Count) paired session(s)." }
    foreach ($rescued in $cases) {
        Write-Host "Upper Reach total=$($results[$rescued].Rooms) Starter Meat $($results[$rescued].Placement)"
        Write-Host "PASS Starter Meat $rescued seed=-2000510018 layout=$($results[$rescued].Layout)"
    }
    if ($cases.Count -eq 2) { Write-Host 'PASS Starter Meat eligibility changed the Upper Reach layout.' }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_STARTER_ROOM','RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_HUB_SHOPS') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
# The solo guard has also verified cleanup before publishing this fixture.
if ($results.Starter) { Write-Host "[ShopArchive] starter=$($results.Starter)" }
