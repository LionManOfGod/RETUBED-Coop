[CmdletBinding(DefaultParameterSetName='Run')]
param(
    [Parameter(Mandatory,ParameterSetName='Run')][guid]$CompletedProfile,
    [Parameter(Mandatory,ParameterSetName='Replay')][datetime]$VerifySince,
    [switch]$SecondFacility
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
if ($PSCmdlet.ParameterSetName -eq 'Run') {
    # Only the host has finished a campaign. The guest has no local history
    # and would choose Upper Reach for this seed. Rejoin skips the usual
    # stash withdrawal, so start both players with empty disposable accounts.
    $source = "$lab/PairHost/profiles/$CompletedProfile/coop/slot-1"
    $history = @(Get-Content -LiteralPath "$source/run-history.json" -Raw | ConvertFrom-Json)
    if ($history.Count -ne 1 -or $history[0].died -or $history[0].depthLevel -ne 5) {
        throw 'Supply a host profile with one completed six-facility campaign.'
    }
    $session = [guid]::NewGuid()
    $dest = "$lab/PairHost/profiles/$session/coop/slot-1"
    $null = New-Item -ItemType Directory -Path $dest
    foreach ($file in 'run-history.json','WorkOrders.json.gz') {
        Copy-Item -LiteralPath "$source/$file" -Destination $dest
    }
    $variables = @{
        RETUBED_COOP_TRIAL_SEED = '-2000510018'
        RETUBED_COOP_TRIAL_REJOIN = 'write'
        RETUBED_COOP_TRIAL_REJOIN_SECOND = [int]$SecondFacility.IsPresent
        RETUBED_COOP_TRIAL_DISCONNECT = '1'
        RETUBED_COOP_TRIAL_GUN_GRID = '1'
    }
    foreach ($flag in 'MENU','COLD_RETURN','REPEAT_HANDS','EARLY_RETURN','SHORT_SLIDES','REJOIN_STACKS','TRAVEL_HANDS','REJOIN_GRID','PARKED_REWARD','KEEP','VERIFY_DROPS',
        'REPEAT','NEXT','CHAIN','FULL','SANDBOX','TRANSIT','ALTERNATE','WIPE','HUB_EXIT') {
        $variables["RETUBED_COOP_TRIAL_$flag"] = $null
    }
    $previous = @{}
    try {
        foreach ($key in $variables.Keys) {
            $previous[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key,$variables[$key])
        }
        $VerifySince = Get-Date
        Write-Host "Shuffled restart profile $session started $($VerifySince.ToString('o'))"
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $session
    } finally {
        foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
    }
}

# Keep the full native restart proof, including eight distinct drops,
# restored damage, ticket replacement and enemy targeting after reconnect.
& "$PSScriptRoot/GuestRestart.ps1" -VerifySince $VerifySince -SecondFacility:$SecondFacility
$logs = @(foreach ($role in 'Host','Guest') {
    Get-ChildItem "$lab/Pair$role/logs/player_*.log" |
        Where-Object { $_.CreationTime -ge $VerifySince } | Sort-Object CreationTime
})
if ($logs.Count -ne 3) { throw 'Expected one host, one original guest and one restarted guest.' }
$maps = @('FLevel_Bunker1_InfectedReach','FLevel_Bunker4_Habs')
$seeds = @(1662047190,386793928)
$last = [int]$SecondFacility.IsPresent
$expected = @{}
for ($i=0; $i -lt 3; $i++) {
    $lines = Get-Content -LiteralPath $logs[$i].FullName
    $failures = @($lines -match '^(?:\[(?:Error|Fatal)\s*:[^\]]+\]\s*)?[\w.]*Exception:|^\[(Error|Fatal)\s*:\s*Facility Shuffle\]')
    if ($failures.Count) { throw "Unexpected error in $($logs[$i].Name) $($failures[0])" }
    $profile = @($lines -match '^\[Recomp\] user data folder ')
    if ($profile.Count -ne 1 -or $profile[0] -notmatch '[\\/]profiles[\\/]([a-f0-9-]{36})$') { throw 'Missing profile ID.' }
    $id = [guid]$Matches[1]
    if (!$i -and $PSCmdlet.ParameterSetName -eq 'Replay') { $session = $id }
    if (($id -eq $session) -ne ($i -lt 2)) { throw 'Expected the restarted guest in a fresh profile.' }
    if (!$i) {
        foreach ($marker in '[Orders] Restored host work orders.','[Stash] Loaded host=True items=0','[Stash] Loaded host=False items=0') {
            if ($marker -cnotin $lines) { throw "Missing $marker" }
        }
    } elseif (Test-Path -LiteralPath "$lab/PairGuest/profiles/$id/coop/slot-1/run-history.json") {
        throw 'Guest unexpectedly has a local campaign history.'
    }
    $route = @($lines -cmatch '^\[Campaign\] Applying host route |^\[Info\s*:\s*Facility Shuffle\] Seed |^\[Campaign\] Facility Shuffle order=')
    $proof = @()
    if ($i) { $proof += '[Campaign] Applying host route 1073741827' }
    $proof += '[Info   :Facility Shuffle] Seed -2000510018: Infected Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge',
        '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
    if (@($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.12\.0\]$').Count -ne 1 -or
        !$route.Count -or (Compare-Object $route $proof -SyncWindow 0 -CaseSensitive)) {
        throw "Incorrect Shuffle selection in $($logs[$i].Name)."
    }
    $first = if ($i -eq 2) { $last } else { 0 }
    $records = @($lines -cmatch '^\[Facility\] Beginning level generation |^\[Campaign\] (Doors=|Generated seed=)')
    if ($records.Count -ne 3*($last-$first+1) -or
        [array]::IndexOf($lines,$route[-1]) -ge [array]::IndexOf($lines,$records[0])) {
        throw "Missing generation records after Shuffle in $($logs[$i].Name)."
    }
    foreach ($stage in $first..$last) {
        $offset = 3*($stage-$first)
        $map = "extref://footlong.base/FacilityLevel/$($maps[$stage])"
        $row = $records[$offset..($offset+2)]
        if (!$row[0].StartsWith("[Facility] Beginning level generation of $map and seed $($seeds[$stage]). Weather is ") -or
            $row[1] -cnotmatch '^\[Campaign\] Doors=\d+ controls=\d+ multi=\d+$' -or
            $row[2] -cnotmatch "^\[Campaign\] Generated seed=-2000510018 level=$([regex]::Escape($map)) rooms=[1-9]\d* layout=(?!00000000)[A-F0-9]{8}$") {
            throw "Unexpected shuffled destination at stage $stage in $($logs[$i].Name)."
        }
        if (!$i) { $expected[$stage] = $row }
        elseif (Compare-Object $expected[$stage] $row -CaseSensitive -SyncWindow 0) {
            throw "Weather, doors or layout changed at shuffled stage $stage."
        }
    }
}
Write-Host "PASS fresh guest applied the completed host's shuffled route at stage $last. $($expected[$last][2])"
