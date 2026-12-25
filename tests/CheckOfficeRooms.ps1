# Layout trials use opposite progress. A selective release starts both peers with both captives.
# 313006320 reproduced native SosigSpawner exceptions and remains available for diagnosis.
[CmdletBinding()]
param(
    [ValidateSet('Both','Fashion','Pocket','None')][string]$Eligible,
    [ValidateSet('Fashion','Pocket')][string]$Release,
    [ValidateSet(313008731,313006320)][int]$Seed = 313008731
)
$ErrorActionPreference = 'Stop'
if ($Release) {
    if ($Eligible -and $Eligible -ne 'Both') { throw 'Invalid Offices release. Both rooms are required.' }
    $Eligible = 'Both'
    $Release = if ($Release -eq 'Fashion') { 'Fashion' } else { 'Pocket' }
}
. "$PSScriptRoot/SoloGuard.ps1"
. "$PSScriptRoot/ShopProfiles.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid Offices installation. Expected the game beside ModDev.'
}
$roots = @(Get-SoloRoots -InstallRoot $install)
$levelSeed = if ($Seed -eq 313006320) { 1135325750 } else { 2063655034 }
$cases = @('Both','Fashion','Pocket','None')
if ($Eligible) { $cases = @($cases -eq $Eligible) }

function Get-OfficeLogs([string]$Role) {
    $dir = "$project/build/lab/Pair$Role/logs"
    if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File }
}

function Read-OfficeRelease([string]$Role,[string[]]$Lines) {
    $events = @($Lines -match '^\[(OfficeRelease\]|Release\]|Campaign\] (Generated |PASS locked press)|CardTrial\])')
    $server = $Role -ceq 'Host'
    $expected = if ($server) { 12 } else { 11 }
    if ($events.Count -ne $expected -or $events[0] -cnotmatch '^\[Campaign\] Generated ' -or
        $events[1] -cnotmatch '^\[Campaign\] PASS locked press rejected and unlocked door=(0|[1-9][0-9]{0,2})$') {
        throw "Invalid Offices door trial for $Role."
    }
    $ordinary = [int]$Matches[1]
    if ($events[3] -cne '[CardTrial] Trying SecCard_L0 on SecLock_L0' -or
        $events[5] -cnotmatch '^\[Release\] Ready door=(0|[1-9][0-9]{0,2}) reader=(0|[1-9][0-9]{0,2}) local=1$') {
        throw "Invalid Offices reader for $Role."
    }
    $door = [int]$Matches[1]
    $reader = [int]$Matches[2]
    $bits = @{ Fashion=8; Pocket=4 }
    $other = if ($Release -ceq 'Fashion') { 'Pocket' } else { 'Fashion' }
    $start = "role=$Role target=$Release bit=$($bits[$Release]) door=$door other=$other bit=$($bits[$other])"
    $end = 'locked=True trapped=True confirmed=False local=1'
    if ($events[2] -cnotmatch "^\[OfficeRelease\] Ready $start door=(0|[1-9][0-9]{0,2}) $end$") {
        throw "Invalid Offices other merchant before release for $Role."
    }
    $otherDoor = [int]$Matches[1]
    if ($otherDoor -ge 200 -or $otherDoor -in $ordinary,$door -or
        $events[-1] -cne "[OfficeRelease] PASS $start door=$otherDoor $end") {
        throw "Invalid Offices other merchant after release for $Role."
    }
    if ($ordinary -ge 200 -or $door -eq $ordinary -or $door -ge 200 -or $reader -ge 128 -or
        $events[4] -cnotmatch "^\[CardTrial\] reader=$reader target=\(.+\) pickup=\(.+\) min=\(.+\) max=\(.+\)$" -or
        $events[-4] -cne '[CardTrial] PASS guest L0 keycard accepted once') {
        throw "Invalid Offices card controls for $Role."
    }
    if ($events[-3] -cnotmatch "^\[Release\] Accepted door=$door reader=$reader card=([1-9][0-9]{0,9})$" -or
        [long]$Matches[1] -gt [uint32]::MaxValue) { throw "Invalid Offices card identity for $Role." }
    $card = $Matches[1]
    if ($server) {
        if ($events[6] -cne '[CardTrial] PASS downed guest blocked with valid held card' -or
            $events[7] -cne "[Release] Downed door=$door reader=$reader card=$card locked=True local=1") {
            throw 'Invalid Offices downed guest protection.'
        }
    } elseif ($events[6] -cne "[CardTrial] Holding $card") {
        throw 'Invalid Offices guest card.'
    }
    $local = if ($server) { 2 } else { 1 }
    if ($events[-2] -cnotmatch "^\[Release\] PASS door=$door reader=$reader card=$card control=(-1|0|[1-9][0-9]{0,2}) opens=1 local=$local$" -or
        [int]$Matches[1] -gt 255) { throw "Invalid Offices release proof for $Role." }
    "ordinary=$ordinary door=$door reader=$reader card=$card control=$($Matches[1]) other=$other door=$otherDoor"
}

function Confirm-OfficeCheckpoint([string]$Profile) {
    $file = "$Profile/coop/slot-1/WorkOrders.json.gz"
    try {
        $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
        $inputJson = [IO.StreamReader]::new($gzip)
        try { $flags = ($inputJson.ReadToEnd() | ConvertFrom-Json).Data.CoopFlags } finally { $inputJson.Dispose() }
    } catch { throw "Invalid Offices checkpoint. $($_.Exception.Message)" }
    if ($null -eq $flags) { throw 'Invalid Offices flag dictionary.' }
    foreach ($name in 'Fashion','Pocket') {
        $index = if ($name -ceq 'Fashion') { 2 } else { 1 }
        $key = "extref://footlong.base/FacilityFlag/FoundMerchant_$($index)_$($name)Meat"
        $entry = $flags.PSObject.Properties[$key]
        # Unchanged flags may be absent and use the native initial value of 1.
        if (!$entry -and $name -cne $Release) { continue }
        $expected = if ($name -ceq $Release) { 2 } else { 1 }
        if (!$entry -or $entry.Name -cne $key -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or
            $entry.Value -ne $expected) { throw "Invalid Offices saved $name release flag." }
    }
}

function Read-OfficeProof([string]$Role,[string]$Mode,[string]$Profile,[hashtable]$Previous) {
    $logs = @(Get-OfficeLogs $Role | Where-Object { !$Previous.ContainsKey($_.FullName) })
    if ($logs.Count -ne 1) { throw "Invalid Offices log count for $Role." }
    $path = $logs[0].FullName
    $report = "$path.summary.txt"
    if (!(Test-Path -LiteralPath $report -PathType Leaf)) { throw "Invalid Offices summary for $Role." }
    $status = @(Get-Content -LiteralPath $report -TotalCount 3)
    if ($status.Count -ne 3 -or $status[0] -ne $path -or
        $status[1] -cne 'exceptions: 0 (0 distinct)' -or $status[2] -cne 'no crash') {
        throw "Invalid Offices shutdown for $Role."
    }
    $lines = @(Get-Content -LiteralPath $path)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $Profile" -or
        ($lines -match '^\[(Error|Fatal)\s*:\s*(Multiplayer by LionManOfGod|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid Offices profile or plugin failure for $Role."
    }
    $merchants = 'Fashion','Pocket'
    $flags = @{}
    foreach ($merchant in $merchants) {
        $enabled = $Mode -eq 'Both' -or $Mode -eq $merchant
        $flags[$merchant] = if ($Release -or $enabled -eq ($Role -eq 'Host')) { 1 } else { 2 }
    }
    $level = 'extref://footlong.base/FLevel_Bunker2_Offices'
    $route = @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle |^\[Info\s*:\s*Facility Shuffle\] (Facility Shuffle ready|Seed )|^\[Campaign\] Applying host route ')
    if ($route.Count -ne (3 + [int]($Role -eq 'Guest')) -or
        $route[0] -cnotmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.16\.0\]$' -or
        $route[1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$' -or
        ($Role -eq 'Guest' -and $route[2] -cne '[Campaign] Applying host route 1073741825') -or
        $route[-1] -cnotmatch ('^\[Info\s*:\s*Facility Shuffle\] Seed ' + $Seed + ': Offices -> Upper Reach -> Stilts -> Warehouses -> Habs -> Bridge$')) {
        throw "Invalid Offices shuffle selection for $Role."
    }
    $proof = @($lines -cmatch '^\[(Office|Starter|Hoarding|Rescue)\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
    if ($proof.Count -ne 8 -or
        $proof[0] -cne "[Office] Hub role=$Role fashion=$($flags.Fashion) pocket=$($flags.Pocket)" -or
        $proof[1] -cne '[Campaign] Facility Shuffle order=1,0,4,2,3,5' -or
        [array]::IndexOf($lines,$paths[0]) -ge [array]::IndexOf($lines,$proof[0]) -or
        [array]::IndexOf($lines,$route[1]) -ge [array]::IndexOf($lines,$proof[0]) -or
        [array]::IndexOf($lines,$proof[0]) -ge [array]::IndexOf($lines,$route[2]) -or
        [array]::IndexOf($lines,$route[-1]) -ge [array]::IndexOf($lines,$proof[1]) -or
        $proof[2] -cne "[Facility] Beginning level generation of $level and seed $levelSeed. Weather is extref:///") {
        throw "Invalid Offices markers or order for $Role."
    }
    $placements = @()
    $positions = @()
    # Native modifier slot 0 is Fashion. The merchant numbers run in the opposite order.
    for ($i=0; $i -lt 2; $i++) {
        $merchant = $merchants[$i]
        $enabled = $Mode -eq 'Both' -or $Mode -eq $merchant
        $effective = if ($enabled) { 1 } else { 2 }
        $detail = "role=$Role merchant=$merchant local=$($flags[$merchant])"
        $prefix = "[Office] Generated $detail "
        $profileLine = "Room profile: extref://footlong.base/Room_Bunker_NPC_$($merchant)Meat"
        if ($proof[3+$i] -cne "[Office] Layout $detail eligible=$enabled effective=$effective" -or
            !$proof[5+$i].StartsWith($prefix) -or @($lines -ceq $profileLine).Count -ne [int]$enabled -or
            ($enabled -and ([array]::IndexOf($lines,$profileLine) -le [array]::IndexOf($lines,$proof[4]) -or
                [array]::IndexOf($lines,$profileLine) -ge [array]::IndexOf($lines,$proof[5])))) {
            throw "Invalid Offices $merchant decision or native profile for $Role."
        }
        $placement = $proof[5+$i].Substring($prefix.Length)
        if ($enabled) {
            if ($placement -cnotmatch '^rooms=1 locks=[1-9][0-9]* position=(-?\d+,-?\d+,-?\d+),-?\d+$' -or
                $Matches[1] -in $positions) { throw "Invalid Offices $merchant placement for $Role." }
            $positions += $Matches[1]
        } elseif ($placement -cne 'rooms=0 locks=0 position=none') {
            throw "Invalid Offices absent $merchant for $Role."
        }
        $placements += "$merchant $placement"
    }
    $generated = [regex]::Escape("[Campaign] Generated seed=$Seed level=$level ")
    if ($proof[7] -cnotmatch ('^' + $generated + 'rooms=([1-9][0-9]*) layout=([0-9A-F]{8})$') -or
        $Matches[2] -ceq '00000000') { throw "Invalid Offices generation for $Role." }
    $result = [pscustomobject]@{ Placement=($placements -join ' / '); Rooms=$Matches[1]; Layout=$Matches[2]; Generation=$proof[2]; Release=$null }
    if ($Release) { $result.Release = Read-OfficeRelease $Role $lines }
    elseif ($lines -match '^\[(Release|OfficeRelease)\]') { throw "Invalid Offices release outside trial for $Role." }
    $result
}

$prior = @{}
$results = @{}
$archive = @{}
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
        foreach ($mode in $cases) {
            $id = [guid]::NewGuid()
            $profiles = @{}
            $previous = @{}
            foreach ($side in 'Host','Guest') {
                $profiles[$side] = [IO.Path]::GetFullPath("$project/build/lab/Pair$side/profiles/$id")
                if (Test-Path -LiteralPath $profiles[$side]) { throw 'Invalid Offices profile reuse.' }
                foreach ($log in Get-OfficeLogs $side) { $previous[$log.FullName] = $true }
            }
            $env:RETUBED_COOP_TRIAL_SEED = "$Seed"
            $env:RETUBED_COOP_TRIAL_OFFICE_ROOM = $mode.ToLowerInvariant()
            if ($Release) { $env:RETUBED_COOP_TRIAL_OFFICE_RELEASE = $Release.ToLowerInvariant() }
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $id
            $leader = Read-OfficeProof Host $mode $profiles.Host $previous
            $peer = Read-OfficeProof Guest $mode $profiles.Guest $previous
            if ($leader.Placement -cne $peer.Placement -or $leader.Rooms -cne $peer.Rooms -or
                $leader.Layout -cne $peer.Layout -or $leader.Generation -cne $peer.Generation) {
                throw 'Invalid Offices layout agreement.'
            }
            if ($Release) {
                if (!$leader.Release -or $leader.Release -cne $peer.Release) { throw 'Invalid Offices paired door evidence.' }
                Confirm-OfficeCheckpoint $profiles.Host
                if ($Seed -eq 313008731) {
                    try { Assert-ShopArchive "$project/build/lab" $id $Release }
                    catch { throw 'Invalid Offices shop archive.' }
                    $archive.Id = $id
                }
                Write-Host "Verified Offices release $($leader.Release)"
            }
            $results[$mode] = $leader
        }
    }
    if (@($results.Values.Layout | Sort-Object -Unique).Count -ne $cases.Count -or
        @($results.Values.Generation | Sort-Object -Unique).Count -ne 1) {
        throw 'Invalid Offices comparison. Expected identical level settings and distinct layouts.'
    }
    foreach ($mode in $cases) {
        Write-Host "Offices total=$($results[$mode].Rooms) $($results[$mode].Placement)"
        if ($Release) { Write-Host "PASS Offices release $Release seed=$Seed layout=$($results[$mode].Layout)" }
        else { Write-Host "PASS Offices $mode seed=$Seed layout=$($results[$mode].Layout)" }
    }
    if ($cases.Count -eq 4) { Write-Host 'PASS four distinct Offices layouts with opposite merchant progress.' }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_OFFICE_RELEASE','RETUBED_COOP_TRIAL_OFFICE_ROOM','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
# Publish the default-seed source only after solo guard and environment cleanup.
if ($archive.Id) { Write-Host "[ShopArchive] $($Release.ToLowerInvariant())=$($archive.Id)" }
