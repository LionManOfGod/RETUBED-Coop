# Select the host-eligible merchants. The guest always starts with opposite progress.
# 313006320 reproduced native SosigSpawner exceptions and remains available for diagnosis.
[CmdletBinding()]
param(
    [ValidateSet('Both','Fashion','Pocket','None')][string]$Eligible,
    [ValidateSet(313008731,313006320)][int]$Seed = 313008731
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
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
        ($lines -match '^\[(Error|Fatal)\s*:\s*(RETUBED Co-op|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid Offices profile or plugin failure for $Role."
    }
    $merchants = 'Fashion','Pocket'
    $flags = @{}
    foreach ($merchant in $merchants) {
        $enabled = $Mode -eq 'Both' -or $Mode -eq $merchant
        $flags[$merchant] = if ($enabled -eq ($Role -eq 'Host')) { 1 } else { 2 }
    }
    $level = 'extref://footlong.base/FLevel_Bunker2_Offices'
    $route = @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle |^\[Info\s*:\s*Facility Shuffle\] (Facility Shuffle ready|Seed )|^\[Campaign\] Applying host route ')
    if ($route.Count -ne (3 + [int]($Role -eq 'Guest')) -or
        $route[0] -cnotmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.12\.0\]$' -or
        $route[1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$' -or
        ($Role -eq 'Guest' -and $route[2] -cne '[Campaign] Applying host route 1073741825') -or
        $route[-1] -cnotmatch ('^\[Info\s*:\s*Facility Shuffle\] Seed ' + $Seed + ': Offices -> Upper Reach -> Stilts -> Warehouses -> Habs -> Bridge$')) {
        throw "Invalid Offices shuffle selection for $Role."
    }
    $proof = @($lines -cmatch '^\[(Office|Starter|Rescue|Release)\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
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
    [pscustomobject]@{ Placement=($placements -join ' / '); Rooms=$Matches[1]; Layout=$Matches[2]; Generation=$proof[2] }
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
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $id
            $leader = Read-OfficeProof Host $mode $profiles.Host $previous
            $peer = Read-OfficeProof Guest $mode $profiles.Guest $previous
            if ($leader.Placement -cne $peer.Placement -or $leader.Rooms -cne $peer.Rooms -or
                $leader.Layout -cne $peer.Layout -or $leader.Generation -cne $peer.Generation) {
                throw 'Invalid Offices layout agreement.'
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
        Write-Host "PASS Offices $mode seed=$Seed layout=$($results[$mode].Layout)"
    }
    if ($cases.Count -eq 4) { Write-Host 'PASS four distinct Offices layouts with opposite merchant progress.' }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_OFFICE_ROOM','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
