# Fresh shuffled Stilts pairs with opposite Hoarding Meat progress or a paired L3 rescue.
[CmdletBinding()]
param([ValidateSet('Guest','Host','Release')][string]$RescuedRole,
      [ValidateSet(313011249,313013883)][int]$Seed = 313011249)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
. "$PSScriptRoot/ShopProfiles.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid Hoarding Meat installation. Expected the game beside ModDev.'
}
$roots = @(Get-SoloRoots -InstallRoot $install)
$levelSeed = if ($Seed -eq 313011249) { 1694457695 } else { 1403771586 }
$cases = @('Guest','Host')
if ($RescuedRole) { $cases = @(@('Guest','Host','Release') -eq $RescuedRole) }

function Get-HoardingLogs([string]$Role) {
    $dir = "$project/build/lab/Pair$Role/logs"
    if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File }
}

function Read-HoardingRelease([string]$Role,[string[]]$Lines) {
    $events = @($Lines -match '^\[(Release\]|Campaign\] (Generated |PASS locked press)|CardTrial\])')
    $server = $Role -ceq 'Host'
    if ($events.Count -ne 12 -or $events[0] -cnotmatch '^\[Campaign\] Generated ' -or
        $events[1] -cnotmatch '^\[Campaign\] PASS locked press rejected and unlocked door=(0|[1-9][0-9]{0,2})$') {
        throw "Invalid Hoarding Meat door trial for $Role."
    }
    $ordinary = [int]$Matches[1]
    if ($events[2] -cne '[CardTrial] Trying SecCard_L0 then SecCard_L3 on SecLock_L3 (Footlong.Content.SecLockDef)' -or
        $events[4] -cnotmatch '^\[Release\] Ready door=(0|[1-9][0-9]{0,2}) reader=(0|[1-9][0-9]{0,2}) local=1$') {
        throw "Invalid Hoarding Meat reader for $Role."
    }
    $door = [int]$Matches[1]
    $reader = [int]$Matches[2]
    $declined = if ($server) { 5 } else { 6 }
    if ($ordinary -ge 200 -or $door -eq $ordinary -or $door -ge 200 -or $reader -ge 128 -or
        $events[3] -cnotmatch "^\[CardTrial\] reader=$reader target=\(.+\) pickup=\(.+\) min=\(.+\) max=\(.+\)$" -or
        $events[$declined] -cne '[CardTrial] Rejected L0 and retained grip' -or
        $events[9] -cne '[CardTrial] PASS guest keycard rejected then accepted once') {
        throw "Invalid Hoarding Meat card controls for $Role."
    }
    if ($events[$declined+1] -cnotmatch "^\[Release\] Rejected door=$door reader=$reader card=([1-9][0-9]{0,9}) locked=True local=1$" -or
        [long]$Matches[1] -gt [uint32]::MaxValue) { throw "Invalid Hoarding Meat rejected card for $Role." }
    $low = $Matches[1]
    if ($events[10] -cnotmatch "^\[Release\] Accepted door=$door reader=$reader card=([1-9][0-9]{0,9})$" -or
        [long]$Matches[1] -gt [uint32]::MaxValue -or $Matches[1] -eq $low) { throw "Invalid Hoarding Meat accepted card for $Role." }
    $card = $Matches[1]
    if ($server) {
        if ($events[7] -cne '[CardTrial] PASS downed guest blocked with valid held card' -or
            $events[8] -cne "[Release] Downed door=$door reader=$reader card=$card locked=True local=1") {
            throw 'Invalid Hoarding Meat downed guest protection.'
        }
    } elseif ($events[5] -cne "[CardTrial] Holding $low" -or $events[8] -cne "[CardTrial] Holding $card") {
        throw 'Invalid Hoarding Meat guest card.'
    }
    $local = if ($server) { 2 } else { 1 }
    if ($events[11] -cnotmatch "^\[Release\] PASS door=$door reader=$reader card=$card control=(-1|0|[1-9][0-9]{0,2}) opens=1 local=$local$" -or
        [int]$Matches[1] -gt 255) { throw "Invalid Hoarding Meat release proof for $Role." }
    "ordinary=$ordinary door=$door reader=$reader rejected=$low card=$card control=$($Matches[1])"
}

function Confirm-HoardingCheckpoint([string]$Profile) {
    $file = "$Profile/coop/slot-1/WorkOrders.json.gz"
    try {
        $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
        $inputJson = [IO.StreamReader]::new($gzip)
        try { $data = ($inputJson.ReadToEnd() | ConvertFrom-Json).Data } finally { $inputJson.Dispose() }
    } catch { throw "Invalid Hoarding Meat checkpoint. $($_.Exception.Message)" }
    $key = 'extref://footlong.base/FacilityFlag/FoundMerchant_3_HoardingMeat'
    if ($null -eq $data.CoopFlags) { throw 'Invalid Hoarding Meat flag dictionary.' }
    $entry = $data.CoopFlags.PSObject.Properties[$key]
    if (!$entry -or $entry.Name -cne $key -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or
        $entry.Value -ne 2) { throw 'Invalid Hoarding Meat saved release flag.' }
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
        ($lines -match '^\[(Error|Fatal)\s*:\s*(Multiplayer by LionManOfGod|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
        throw "Invalid Hoarding Meat profile or plugin failure for $Role."
    }
    $flag = if ($Rescued -eq $Role) { 2 } else { 1 }
    $eligible = $Rescued -in 'Guest','Release'
    $effective = if ($eligible) { 1 } else { 2 }
    $level = 'extref://footlong.base/FacilityLevel/FLevel_Bunker5_Stilts'
    $route = @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle |^\[Info\s*:\s*Facility Shuffle\] (Facility Shuffle ready|Seed )|^\[Campaign\] Applying host route ')
    if ($route.Count -ne (3 + [int]($Role -eq 'Guest')) -or
        $route[0] -cnotmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.16\.0\]$' -or
        $route[1] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Facility Shuffle ready\.$' -or
        ($Role -eq 'Guest' -and $route[2] -cne '[Campaign] Applying host route 1073741825') -or
        $route[-1] -cnotmatch ('^\[Info\s*:\s*Facility Shuffle\] Seed ' + $Seed + ': Stilts -> Habs -> Offices -> Upper Reach -> Warehouses -> Bridge$')) {
        throw "Invalid Hoarding Meat shuffle selection for $Role."
    }
    $proof = @($lines -cmatch '^\[(Hoarding|Starter|Rescue|Office|OfficeRelease)\]|^\[Campaign\] (Generated |Facility Shuffle order=)|^\[Facility\] Beginning level generation ')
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
    $result = [pscustomobject]@{ Placement=$placement; Rooms=$Matches[1]; Layout=$Matches[2]; Generation=$proof[2]; Release=$null }
    if ($Rescued -eq 'Release') {
        $native = 'Room profile: extref://footlong.base/Room_Bunker_NPC_HoardingMeat'
        if (@($lines -ceq $native).Count -ne 1 -or [array]::IndexOf($lines,$native) -le [array]::IndexOf($lines,$proof[3]) -or
            [array]::IndexOf($lines,$native) -ge [array]::IndexOf($lines,$proof[4])) {
            throw "Invalid Hoarding Meat native profile for $Role."
        }
        $result.Release = Read-HoardingRelease $Role $lines
    } elseif ($lines -match '^\[Release\]') { throw "Invalid Hoarding Meat release outside trial for $Role." }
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
            if ($rescued -eq 'Release') {
                if (!$leader.Release -or $leader.Release -cne $peer.Release) { throw 'Invalid Hoarding Meat paired door evidence.' }
                Confirm-HoardingCheckpoint $profiles.Host
                if ($Seed -eq 313011249) {
                    try { Assert-ShopArchive "$project/build/lab" $id 'Hoarding' }
                    catch { throw 'Invalid Hoarding Meat shop archive.' }
                    $archive.Id = $id
                }
                Write-Host "Verified Hoarding Meat release $($leader.Release)"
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
# Publish the default-seed source only after solo guard and environment cleanup.
if ($archive.Id) { Write-Host "[ShopArchive] hoarding=$($archive.Id)" }
