# Fresh shuffled Stilts pairs with opposite Hoarding Meat progress.
[CmdletBinding()]
param([ValidateSet('Guest','Host')][string]$RescuedRole,
      [ValidateSet(313011249,313013883)][int]$Seed = 313011249)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid Hoarding Meat installation. Expected the game beside ModDev.'
}
$roots = @(Get-SoloRoots -InstallRoot $install)
$levelSeed = if ($Seed -eq 313011249) { 1694457695 } else { 1403771586 }
$cases = @('Guest','Host')
if ($RescuedRole) { $cases = @($cases -eq $RescuedRole) }

function Get-HoardingLogs([string]$Role) {
    $dir = "$project/build/lab/Pair$Role/logs"
    if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File }
}

function Read-HoardingProof([string]$Role,[string]$Rescued,[string]$Profile,[hashtable]$Previous) {
    $logs = @(Get-HoardingLogs $Role | Where-Object { !$Previous.ContainsKey($_.FullName) })
    if ($logs.Count -ne 1) { throw "Invalid Hoarding Meat log count for $Role." }
    $path = $logs[0].FullName
    $report = "$path.summary.txt"
    if (!(Test-Path -LiteralPath $report -PathType Leaf)) { throw "Invalid Hoarding Meat summary for $Role." }
    $status = @(Get-Content -LiteralPath $report -TotalCount 3)
    if ($status.Count -ne 3 -or $status[0] -ne $path -or
        $status[1] -cne 'exceptions: 0 (0 distinct)' -or $status[2] -cne 'no crash') {
        throw "Invalid Hoarding Meat shutdown for $Role."
    }
    $lines = @(Get-Content -LiteralPath $path)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $Profile" -or
        ($lines -match '^\[(Error|Fatal)\s*:\s*(RETUBED Co-op|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid Hoarding Meat profile or plugin failure for $Role."
    }
    $flag = if ($Rescued -eq $Role) { 2 } else { 1 }
    $eligible = $Rescued -eq 'Guest'
    $effective = if ($eligible) { 1 } else { 2 }
    $level = 'extref://footlong.base/FacilityLevel/FLevel_Bunker5_Stilts'
    $route = @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle |^\[Info\s*:\s*Facility Shuffle\] (Facility Shuffle ready|Seed )|^\[Campaign\] Applying host route ')
    if ($route.Count -ne (3 + [int]($Role -eq 'Guest')) -or
        $route[0] -cnotmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.12\.0\]$' -or
        $route[1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$' -or
        ($Role -eq 'Guest' -and $route[2] -cne '[Campaign] Applying host route 1073741825') -or
        $route[-1] -cnotmatch ('^\[Info\s*:\s*Facility Shuffle\] Seed ' + $Seed + ': Stilts -> Habs -> Offices -> Upper Reach -> Warehouses -> Bridge$')) {
        throw "Invalid Hoarding Meat shuffle selection for $Role."
    }
    $proof = @($lines -cmatch '^\[(Hoarding|Starter|Rescue|Release)\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
    $prefix = "[Hoarding] Generated role=$Role local=$flag "
    if ($proof.Count -ne 6 -or
        $proof[0] -cne "[Hoarding] Hub role=$Role local=$flag" -or
        $proof[1] -cne '[Campaign] Facility Shuffle order=4,3,1,0,2,5' -or
        [array]::IndexOf($lines,$route[-1]) -ge [array]::IndexOf($lines,$proof[1]) -or
        !$proof[2].StartsWith("[Facility] Beginning level generation of $level and seed ${levelSeed}. Weather is ") -or
        $proof[3] -cne "[Hoarding] Layout role=$Role local=$flag eligible=$eligible effective=$effective" -or
        !$proof[4].StartsWith($prefix)) {
        throw "Invalid Hoarding Meat markers or order for $Role."
    }
    $placement = $proof[4].Substring($prefix.Length)
    if (($eligible -and $placement -cnotmatch '^rooms=1 locks=[1-9][0-9]* position=(-?[0-9]+,){3}-?[0-9]+$') -or
        (!$eligible -and $placement -cne 'rooms=0 locks=0 position=none')) {
        throw "Invalid Hoarding Meat placement for $Role."
    }
    $generated = [regex]::Escape("[Campaign] Generated seed=$Seed level=$level ")
    if ($proof[5] -cnotmatch ('^' + $generated + 'rooms=([1-9][0-9]*) layout=([0-9A-F]{8})$') -or
        $Matches[2] -ceq '00000000') { throw "Invalid Hoarding Meat generation for $Role." }
    [pscustomobject]@{ Placement=$placement; Rooms=$Matches[1]; Layout=$Matches[2]; Generation=$proof[2] }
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
                if (Test-Path -LiteralPath $profiles[$side]) { throw 'Invalid Hoarding Meat profile reuse.' }
                foreach ($log in Get-HoardingLogs $side) { $previous[$log.FullName] = $true }
            }
            $env:RETUBED_COOP_TRIAL_SEED = [string]$Seed
            $env:RETUBED_COOP_TRIAL_HOARDING_ROOM = $rescued.ToLowerInvariant()
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $id
            $leader = Read-HoardingProof Host $rescued $profiles.Host $previous
            $peer = Read-HoardingProof Guest $rescued $profiles.Guest $previous
            if ($leader.Placement -cne $peer.Placement -or $leader.Rooms -cne $peer.Rooms -or
                $leader.Layout -cne $peer.Layout -or $leader.Generation -cne $peer.Generation) {
                throw 'Invalid Hoarding Meat layout agreement.'
            }
            $results[$rescued] = $leader
        }
    }
    if ($cases.Count -eq 2 -and ($results.Guest.Generation -cne $results.Host.Generation -or
        $results.Guest.Layout -ceq $results.Host.Layout)) {
        throw 'Invalid Hoarding Meat comparison. Expected identical level settings and different layouts.'
    }
    foreach ($rescued in $cases) {
        Write-Host "Stilts total=$($results[$rescued].Rooms) Hoarding Meat $($results[$rescued].Placement)"
        Write-Host "PASS Hoarding Meat $rescued seed=$Seed layout=$($results[$rescued].Layout)"
    }
    if ($cases.Count -eq 2) { Write-Host 'PASS Hoarding Meat eligibility changed the Stilts layout.' }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_HOARDING_ROOM','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
