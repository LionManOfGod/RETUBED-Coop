# The rescued role starts at 2. Only the host's flag controls room placement.
[CmdletBinding()]
param(
    [ValidateSet('Guest','Host')][string]$RescuedRole,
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
if ($RescuedRole) { $cases = @($cases -eq $RescuedRole) }
$level = 'extref://footlong.base/FLevel_Bunker3_Warehouses'
$route = if ($Seed -eq 313005738) { '2,0,4,3,1,5' } else { '2,0,1,4,3,5' }
$levelSeed = if ($Seed -eq 313005738) { 1630029881 } else { 165649523 }

function Get-RescueLogs([string]$Role) {
    $dir = "$project/build/lab/Pair$Role/logs"
    if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File }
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
        ($lines -match '^\[(Error|Fatal)\s*:(RETUBED Co-op|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid rescue profile or plugin failure for $Role."
    }
    $flag = if ($Rescued -eq $Role) { 2 } else { 1 }
    $eligible = $Rescued -eq 'Guest'
    $effective = if ($eligible) { 1 } else { 2 }
    $proof = @($lines -cmatch '^\[Rescue\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
    $prefix = "[Rescue] Generated role=$Role local=$flag "
    if ($proof.Count -ne 6 -or
        $proof[0] -cne "[Rescue] Hub role=$Role local=$flag" -or
        $proof[1] -cne "[Campaign] Facility Shuffle order=$route" -or
        !$proof[2].StartsWith("[Facility] Beginning level generation of $level and seed $levelSeed. Weather is ") -or
        $proof[3] -cne "[Rescue] Layout role=$Role local=$flag eligible=$eligible effective=$effective" -or
        !$proof[4].StartsWith($prefix)) {
        throw "Invalid rescue markers or order for $Role."
    }
    $placement = $proof[4].Substring($prefix.Length)
    if (($eligible -and $placement -cnotmatch '^rooms=1 locks=[1-9][0-9]* position=(-?[0-9]+,){3}-?[0-9]+$') -or
        (!$eligible -and $placement -cne 'rooms=0 locks=0 position=none')) {
        throw "Invalid rescue placement for $Role."
    }
    $generated = [regex]::Escape("[Campaign] Generated seed=$Seed level=$level ")
    if ($proof[5] -cnotmatch ('^' + $generated + 'rooms=([1-9][0-9]*) layout=([0-9A-F]{8})$') -or
        $Matches[2] -eq '00000000') { throw "Invalid rescue generation for $Role." }
    [pscustomobject]@{ Placement=$placement; Rooms=$Matches[1]; Layout=$Matches[2] }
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
                $leader.Layout -cne $peer.Layout) { throw 'Invalid rescue layout agreement.' }
            $results[$rescued] = $leader
        }
    }
    if ($cases.Count -eq 2 -and $results.Guest.Layout -ceq $results.Host.Layout) {
        throw 'Invalid rescue comparison. Both layouts were identical.'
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
