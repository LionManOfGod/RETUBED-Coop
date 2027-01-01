[CmdletBinding(DefaultParameterSetName='Run')]
param(
    [Parameter(Mandatory,ParameterSetName='Run')][guid]$CompletedProfile,
    [Parameter(Mandatory,ParameterSetName='Replay')][datetime]$VerifySince,
    [Parameter(ParameterSetName='Replay')][datetime]$VerifyUntil,
    [switch]$SecondFacility,
    [switch]$Downed,
    [switch]$Mismatch,
    [ValidateSet('Guest','Host')][string]$InfectedStarter
)
$ErrorActionPreference = 'Stop'
if ($Mismatch -and !$Downed) { throw 'Use -Mismatch with -Downed.' }
if ($Downed -and (!$SecondFacility -or $InfectedStarter -ne 'Host')) { throw 'Use -Downed with -SecondFacility -InfectedStarter Host.' }
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
if ($InfectedStarter) {
    . "$PSScriptRoot/InfectedStarter.ps1"
}
if ($PSCmdlet.ParameterSetName -eq 'Run') {
    # Only the host has finished a campaign. The guest has no local history
    # and would choose Upper Reach for this seed. Rejoin skips the usual
    # stash withdrawal, so start both players with empty disposable accounts.
    $source = "$lab/PairHost/profiles/$CompletedProfile/coop/slot-1"
    if ($InfectedStarter) { Assert-InfectedSource $source }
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
        RETUBED_COOP_TRIAL_TRY_MISMATCH = [int]$Mismatch.IsPresent
        RETUBED_COOP_TRIAL_REJOIN_DOWN = [int]$Downed.IsPresent
        RETUBED_COOP_TRIAL_GUN_GRID = '1'
    }
    foreach ($flag in 'MENU','COLD_RETURN','REPEAT_HANDS','EARLY_RETURN','SHORT_SLIDES','REJOIN_STACKS','TRAVEL_HANDS','REJOIN_GRID','PARKED_REWARD','KEEP','VERIFY_DROPS',
        'REPEAT','NEXT','CHAIN','FULL','SANDBOX','TRANSIT','ALTERNATE','WIPE','HUB_EXIT') {
        $variables["RETUBED_COOP_TRIAL_$flag"] = $null
    }
    if ($InfectedStarter) { Set-InfectedSettings $variables $InfectedStarter }
    $previous = @{}
    try {
        foreach ($key in $variables.Keys) {
            $previous[$key] = [Environment]::GetEnvironmentVariable($key)
            if ($InfectedStarter -and $null -eq $variables[$key]) {
                [Environment]::SetEnvironmentVariable($key,[NullString]::Value)
            } else { [Environment]::SetEnvironmentVariable($key,$variables[$key]) }
        }
        $VerifySince = Get-Date
        Write-Host "Shuffled restart profile $session started $($VerifySince.ToString('o'))"
        if ($InfectedStarter) { Invoke-InfectedPair $session }
        else { & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $session }
    } finally {
        foreach ($key in $previous.Keys) {
            if ($null -eq $previous[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
        }
    }
}

# Keep the full native restart proof, including eight distinct drops,
# restored damage, ticket replacement and enemy targeting after reconnect.
$window = @{ VerifySince=$VerifySince }
if ($Downed) { $window.Downed = $true }
if ($PSBoundParameters.ContainsKey('VerifyUntil')) {
    if ($VerifyUntil -le $VerifySince) { throw 'Invalid shuffled restart replay window.' }
    $window.VerifyUntil = $VerifyUntil
}

$logs = @(foreach ($role in 'Host','Guest') {
    $runs = @(Get-ChildItem -LiteralPath "$lab/Pair$role/logs" -Filter 'player_*.log' -File |
        Where-Object { $_.CreationTime -ge $VerifySince -and (!$VerifyUntil -or $_.CreationTime -lt $VerifyUntil) } |
        Sort-Object CreationTimeUtc)
    if ($Mismatch -and $role -eq 'Guest') {
        if ($runs.Count -ne 3 -or $runs[0].LastWriteTimeUtc -ge $runs[1].CreationTimeUtc -or
            $runs[1].LastWriteTimeUtc -ge $runs[2].CreationTimeUtc) { throw 'Expected three independent guest processes.' }
        $failed = $runs[1]
        $runs = $runs[0,2]
    }
    if ($runs.Count -ne $(if ($role -eq 'Host') { 1 } else { 2 })) { throw "Unexpected shuffled $role process count." }
    $runs
})
if ($Mismatch) {
    $bad = Get-Content -LiteralPath $failed.FullName
    $summary = Get-Content -LiteralPath "$($failed.FullName).summary.txt" -TotalCount 3
    $refusal = @($bad -cmatch '^\[Rejoin\] PASS refused layout ')
    if ($summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        $bad -cmatch '^\[(?:Error|Fatal)|Saved guest return ticket|Restored guest position|Returned to last tracked|Applied host health|PASS live facility' -or
        $refusal.Count -ne 1 -or $refusal[0] -cnotmatch 'expected=([A-F0-9]{8}) received=([A-F0-9]{8}) stage=1 owner=([1-9]\d*)$') {
        throw 'Invalid refused layout evidence.'
    }
    $expectedLayout,$wrongLayout,$failedOwner=$Matches[1],$Matches[2],$Matches[3]
    $loaded = @(Get-Content $logs[2].FullName | Where-Object { $_ -cmatch '^\[Campaign\] Generated seed=' })
    if ($expectedLayout -ceq $wrongLayout -or $loaded.Count -ne 1 -or !$loaded[0].EndsWith("layout=$expectedLayout") -or
        @($bad -ceq $loaded[0].Replace("layout=$expectedLayout","layout=$wrongLayout")).Count -ne 1 -or
        !(Select-String -LiteralPath $logs[2].FullName -SimpleMatch "PASS downed return stage=1 owner=$failedOwner " -Quiet)) {
        throw 'Different stage or owner after rejected layout.'
    }
    $tickets = foreach ($run in $logs[1],$failed) {
        $paths = @(Get-Content $run.FullName | Where-Object { $_ -cmatch '^\[Recomp\] user data folder ' })
        if ($paths.Count -ne 1 -or $paths[0] -cnotmatch 'PairGuest[\\/]profiles[\\/]([a-f0-9-]{36})$') { throw 'Missing ticket profile.' }
        $root = "$lab/PairGuest/profiles/$([guid]$Matches[1])"
        (Get-FileHash -LiteralPath "$root/coop/guest.ticket").Hash
    }
    if ($tickets[0] -ne $tickets[1]) { throw 'Rejected reader changed its ticket.' }
    $window.RejectedLayout = $failed.Name
    Write-Host "PASS refused $wrongLayout before input and recovered $expectedLayout on the same guest."
}
& "$PSScriptRoot/GuestRestart.ps1" @window -SecondFacility:$SecondFacility
if ($logs[0].CreationTimeUtc -ge $logs[1].CreationTimeUtc -or $logs[0].LastWriteTimeUtc -le $logs[2].CreationTimeUtc) {
    throw 'Expected one continuous shuffled host through guest replacement.'
}
$maps = @('FLevel_Bunker1_InfectedReach','FLevel_Bunker4_Habs')
$seeds = @(1662047190,386793928)
$last = [int]$SecondFacility.IsPresent
$expected = @{}
for ($i=0; $i -lt 3; $i++) {
    $lines = Get-Content -LiteralPath $logs[$i].FullName
    $failures = @($lines -match '^(?:\[(?:Error|Fatal)\s*:[^\]]+\]\s*)?[\w.]*Exception:|^\[(Error|Fatal)\s*:\s*Facility Shuffle\]')
    if ($failures.Count) { throw "Unexpected error in $($logs[$i].Name) $($failures[0])" }
    $role = if ($i) { 'Guest' } else { 'Host' }
    $profile = @($lines -cmatch '^\[Recomp\] user data folder ')
    $parent = [IO.Path]::GetFullPath("$lab/Pair$role/profiles")
    if ($profile.Count -ne 1 -or $profile[0] -cnotmatch '^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]profiles[\\/]([a-fA-F0-9-]{36})$') {
        throw "Invalid shuffled $role profile."
    }
    $id = [guid]::ParseExact($Matches[1],'D')
    $folder = Join-Path $parent $id
    if ($id -eq [guid]::Empty -or $profile[0] -ne "[Recomp] user data folder (-recomp-userdata): $folder") {
        throw "Invalid shuffled $role profile."
    }
    if (!$i -and $PSCmdlet.ParameterSetName -eq 'Replay') { $session = $id }
    if (($id -eq $session) -ne ($i -lt 2)) { throw 'Expected the restarted guest in a fresh profile.' }
    $summary = Get-Item -LiteralPath "$($logs[$i].FullName).summary.txt"
    $report = @(Get-Content -LiteralPath $summary.FullName -TotalCount 3)
    if ($report.Count -ne 3 -or [IO.Path]::GetFullPath($report[0]) -ne $logs[$i].FullName -or
        $report[1] -cne 'exceptions: 0 (0 distinct)' -or $report[2] -cne 'no crash' -or
        $logs[$i].LastWriteTimeUtc -gt $summary.LastWriteTimeUtc -or
        @($lines -cmatch '^\[PortTest\] gap coverage final: ').Count -ne 1 -or
        $lines -match '^\[(?:Error|Fatal)\s*:\s*Multiplayer by LionManOfGod\]|^\[Rejoin\] (?:FAIL|ERROR)') {
        throw "Unclean shuffled $role shutdown."
    }
    if ($i -eq 1 -and $summary.LastWriteTimeUtc -ge $logs[2].CreationTimeUtc) {
        throw 'Overlapping shuffled guest lifetimes.'
    }
    if ($i) {
        # Start-Hub copies only coop/ to each fresh profile. Match its persistent
        # player identity without inspecting or logging guest ticket credentials.
        $file = "$folder/coop/player.id"
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -ne 16) {
            throw 'Missing shuffled guest identity.'
        }
        $identity = [guid]::new([IO.File]::ReadAllBytes($file))
        if ($identity -eq [guid]::Empty -or ($i -eq 2 -and $identity -ne $writerId)) {
            throw 'Changed shuffled guest identity.'
        }
        if ($i -eq 1) { $writerId = $identity }
        $tickets = @($lines -cmatch '^(?:\[Info\s+:Multiplayer by LionManOfGod\] )?\[Rejoin\] Saved guest return ticket\.$')
        if ($tickets.Count -ne $(if ($i -eq 1 -and $SecondFacility) { 2 } else { 1 })) {
            throw 'Unexpected shuffled guest ticket count.'
        }
    }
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
    if (@($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.18\.3\]$').Count -ne 1 -or
        !$route.Count -or (Compare-Object $route $proof -SyncWindow 0 -CaseSensitive)) {
        throw "Incorrect Shuffle selection in $($logs[$i].Name)."
    }
    if ($InfectedStarter) {
        $placement = Read-InfectedStarter $lines $i $InfectedStarter $SecondFacility.IsPresent
        if (!$i) { $hostPlacement = $placement }
        elseif (!($SecondFacility -and $i -eq 2) -and $placement -cne $hostPlacement) {
            throw 'Invalid Infected Starter placement agreement.'
        }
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
if ($InfectedStarter) { Write-Host "PASS Infected Starter rescued=$InfectedStarter $hostPlacement" }
