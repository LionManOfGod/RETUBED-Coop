# Shared smoke-only checks for stage zero of a completed host's shuffled campaign.
function Assert-InfectedSource([string]$Source) {
    $file = "$Source/WorkOrders.json.gz"
    $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($gzip)
    try { $flags = ($reader.ReadToEnd() | ConvertFrom-Json).Data.CoopFlags }
    finally { $reader.Dispose() }
    if ($flags -isnot [pscustomobject]) { throw 'Invalid Infected Starter source flags.' }
    $key = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
    $entry = $flags.PSObject.Properties[$key]
    if ($entry -and ($entry.Name -cne $key -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or $entry.Value -ne 1)) {
        throw 'Invalid Infected Starter source. Choose a completed host with Starter Meat still trapped.'
    }
}

function Set-InfectedSettings([hashtable]$Settings,[string]$Rescued) {
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        if (!$Settings.ContainsKey($entry.Name)) { $Settings[$entry.Name] = $null }
    }
    $Settings.RETUBED_COOP_TRADE_INTERRUPT = $null
    $Settings.RETUBED_COOP_PURCHASE_LAB = $null
    $Settings.RETUBED_COOP_TRIAL_INFECTED_STARTER = '1'
    $Settings.RETUBED_COOP_TRIAL_STARTER_ROOM = $Rescued.ToLowerInvariant()
}

function Invoke-InfectedPair([guid]$Id) {
    . "$PSScriptRoot/SoloGuard.ps1"
    $project = Split-Path -Parent $PSScriptRoot
    $install = Split-Path -Parent (Split-Path -Parent $project)
    if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
        throw 'Invalid Infected Starter install. Expected the game beside ModDev.'
    }
    $roots = @(Get-SoloRoots -InstallRoot $install)
    $plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
    try {
        Invoke-SoloGuard -Roots $roots -Action {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $Id
        }
    } finally { $plugin.Dispose() }
}

function Read-InfectedStarter([string[]]$Lines,[int]$Index,[string]$Rescued,[bool]$Second = $false) {
    $role = if ($Index) { 'Guest' } else { 'Host' }
    $phase = if ($Index -ge 2) { 'Rejoin' } else { 'Hub' }
    $local = if ($role -eq $Rescued) { 2 } else { 1 }
    $eligible = $Rescued -eq 'Guest'
    $effective = if ($eligible) { 1 } else { 2 }
    $native = 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat'
    $markers = @($Lines -cmatch '^\[(Starter|Release|Rescue|Office|Hoarding)\]')
    if ($Second -and $Index -ge 2) {
        if ($markers.Count -or $native -cin $Lines) { throw 'Invalid Infected Starter evidence in Habs.' }
        return
    }
    $level = 'extref://footlong.base/FacilityLevel/FLevel_Bunker1_InfectedReach'
    $prefix = "[Starter] Generated role=$role local=$local "
    if ($markers.Count -ne 3 -or $markers[0] -cne "[Starter] $phase role=$role local=$local" -or
        $markers[1] -cne "[Starter] Layout role=$role local=$local eligible=$eligible effective=$effective" -or
        !$markers[2].StartsWith($prefix) -or @($Lines -ceq $native).Count -ne [int]$eligible) {
        throw "Invalid Infected Starter decision for $role $phase."
    }
    $placement = $markers[2].Substring($prefix.Length)
    if (($eligible -and $placement -cnotmatch '^rooms=1 locks=[1-9][0-9]* position=(-?[0-9]+,){3}-?[0-9]+$') -or
        (!$eligible -and $placement -cne 'rooms=0 locks=0 position=none')) {
        throw "Invalid Infected Starter placement for $role $phase."
    }
    $generated = @($Lines -cmatch '^\[Campaign\] Generated seed=')
    if (!$generated.Count -or $generated[0] -cnotmatch ('^' + [regex]::Escape("[Campaign] Generated seed=-2000510018 level=$level ") +
        'rooms=[1-9][0-9]* layout=(?!00000000)[0-9A-F]{8}$')) { throw 'Invalid Infected Starter level.' }
    $ordered = @(
        $markers[0]
        if ($Index) { '[Campaign] Applying host route 1073741827' }
        '[Info   :Facility Shuffle] Seed -2000510018: Infected Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge'
        '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
        "[Facility] Beginning level generation of $level and seed 1662047190. Weather is extref:///"
        $markers[1]
        if ($eligible) { $native }
        $markers[2]
        $generated[0]
    )
    $last = -1
    foreach ($line in $ordered) {
        $at = [array]::IndexOf($Lines,$line)
        if ($at -le $last -or $at -ne [array]::LastIndexOf($Lines,$line)) { throw "Invalid Infected Starter order for $role $phase." }
        $last = $at
    }
    return $placement
}
