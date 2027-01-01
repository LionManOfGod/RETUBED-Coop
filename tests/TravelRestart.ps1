[CmdletBinding()]
param([switch]$ThirdFacility,[switch]$DelayedArrival,[ValidateSet('Host','Guest')][string]$InterruptedPeer,
    [switch]$FacilityShuffle,[switch]$Uploads,[switch]$MissingGuest,[switch]$Torn)
if ($DelayedArrival) { $ThirdFacility = [switch]$true }
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$chain = $env:RETUBED_COOP_TRIAL_CHAIN
$delay = $env:RETUBED_COOP_TRIAL_DELAY_ARRIVAL
$steps = if ($ThirdFacility) { 2 } else { 1 }
$old = $env:RETUBED_COOP_TRIAL_TRANSIT
$oldUploads = $env:RETUBED_COOP_TRIAL_UPLOAD
$oldTorn = $env:RETUBED_COOP_TRIAL_TORN
$oldMissingGuest = $env:RETUBED_COOP_TRIAL_MISSING_GUEST
$oldHealth = $env:RETUBED_COOP_TRIAL_TRAVEL_HEALTH
$seed = $env:RETUBED_COOP_TRIAL_SEED
$next = $env:RETUBED_COOP_TRIAL_NEXT
$write = [guid]::NewGuid()
$read = [guid]::NewGuid()

# Bind the ordered reader events to this exact pair and to the writer's
# original checkpoint, even after one file has been renamed for interruption.
function Assert-TravelReader([string]$Role,[string[]]$Lines,[string]$ProfilePath,
                             [guid]$Key,[int]$Stage,$Snapshot,[bool]$Staged,[string]$RefusalHash = $null) {
    $events = @($Lines -cmatch '^\[Recomp\] user data folder |^\[Transit\] (PASS missing guest|PASS refused withdrawal|Recovered verified staged|Resuming|Retired checkpoint)')
    $expected = @(
        if ($Role -eq 'Host' -and $RefusalHash) {
            "[Transit] PASS missing guest refused step=$Stage staged=$Staged sha256=$RefusalHash"
        }
        if ($Role -eq 'Host') { '[Transit] PASS refused withdrawal, listing and sale before recovery.' }
        if ($Staged) { "[Transit] Recovered verified staged checkpoint step=$Stage host=$($Role -eq 'Host')" }
        "[Transit] Resuming $($Key.ToString('N')) step=$Stage seed=$($Snapshot.Seed) destination=$($Snapshot.Level) levelSeed=$($Snapshot.LevelSeed) leases=$($Snapshot.Leases.Length)"
        '[Transit] Retired checkpoint after layout agreement.'
    )
    $profile = "[Recomp] user data folder (-recomp-userdata): $ProfilePath"
    if ($events.Count -ne $expected.Count+1 -or $events[0].Replace('\','/') -cne $profile.Replace('\','/')) {
        throw "Invalid $Role travel reader profile or event count."
    }
    for ($i = 0; $i -lt $expected.Count; $i++) {
        if ($events[$i+1] -cne $expected[$i]) { throw "Invalid $Role travel reader event $i." }
    }
}

function Get-ShuffledTransition([guid]$Session,[string]$Action) {
    # This trial always launches with seed -2000510018. Shuffle 1.12 moves
    # Habs and Stilts into the second and third slots respectively.
    $destination = 'extref://footlong.base/FacilityLevel/' + @('FLevel_Bunker4_Habs','FLevel_Bunker5_Stilts')[$steps-1]
    $level = [regex]::Escape($destination)
    $baseline = $null
    foreach ($role in 'Host','Guest') {
        $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $lines = Get-Content -LiteralPath $log.FullName
        $orders = @($lines -cmatch '^\[Campaign\] Facility Shuffle order=')
        $seeds = @($lines -cmatch '^\[Info\s*:\s*Facility Shuffle\] Seed ')
        if (!($lines -match "$Session") -or
            @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.18\.3\]$').Count -ne 1 -or
            @($lines -match '^\[(Error|Fatal)\s*:\s*Facility Shuffle\]').Count -or
            $orders.Count -ne 1 -or $orders[0] -cne '[Campaign] Facility Shuffle order=0,3,4,2,1,5' -or
            $seeds.Count -ne 1 -or $seeds[0] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Seed -2000510018: ') {
            throw "Missing or incorrect $role Shuffle route during $Action."
        }
        $moves = @($lines -cmatch "^\[Transit\] $Action \S+ step=$steps ")
        if ($moves.Count -ne 1 -or $moves[0] -cnotmatch "^\[Transit\] $Action ([a-fA-F0-9]{32} step=$steps seed=-2000510018 destination=$level levelSeed=-?\d+) ") {
            throw "Unexpected $role Shuffle checkpoint during $Action."
        }
        $transition = $Matches[1].ToLowerInvariant()
        $proof = @($seeds[0],$transition)
        if ($Action -eq 'Resuming') {
            $generated = @($lines -cmatch '^\[Campaign\] Generated seed=')
            # Only the chained trial emits the stage and level on arrival.
            $arrival = if ($ThirdFacility) {
                "[Campaign] PASS whole party reached next facility step=$steps level=$destination"
            } else {
                '[Info   :Multiplayer by LionManOfGod] PASS whole party reached next facility'
            }
            if ($generated.Count -ne 1 -or $generated[0] -cnotmatch "^\[Campaign\] Generated seed=-2000510018 level=$level rooms=[1-9]\d* layout=(?!00000000)[A-F0-9]{8}$" -or
                @($lines -ceq $arrival).Count -ne 1) {
                throw "Missing $role arrival at shuffled destination $destination."
            }
            $proof += $generated[0]
        }
        if ($baseline -and (Compare-Object $baseline $proof -CaseSensitive -SyncWindow 0)) {
            throw "Host and guest disagree on shuffled travel during $Action."
        }
        $baseline = $proof
    }
    return $transition
}

try {
    $env:RETUBED_COOP_TRIAL_TORN = if ($Torn) { $write.ToString('D') } else { $null }
    $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
    $env:RETUBED_COOP_TRIAL_NEXT = '1'
    $env:RETUBED_COOP_TRIAL_CHAIN = [int]$ThirdFacility.IsPresent
    $env:RETUBED_COOP_TRIAL_DELAY_ARRIVAL = [int]$DelayedArrival.IsPresent
    $env:RETUBED_COOP_TRIAL_TRANSIT = 'write'
    if ($Uploads) { $env:RETUBED_COOP_TRIAL_UPLOAD = 'write' }
    $env:RETUBED_COOP_TRIAL_TRAVEL_HEALTH = $write.ToString('D')
    Write-Host "Capture profile $write"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $write -FacilityShuffle:$FacilityShuffle
    if ($FacilityShuffle) { $transition = Get-ShuffledTransition $write 'Saved' }
    if ($DelayedArrival) {
        $guestLog = Get-ChildItem "$project/build/lab/PairGuest/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $events = @(Select-String -LiteralPath $guestLog.FullName -SimpleMatch -Pattern @(
            '[Transit] Deferring guest checkpoint retirement until next Load.',
            '[Transit] PASS next Load retired prior guest checkpoint.',
            '[Transit] Saved scores levels=2 '
        ))
        if ($events.Count -ne 3 -or $events[0].Line -notmatch 'Deferring' -or
            $events[1].Line -notmatch 'PASS next Load' -or $events[2].Line -notmatch 'Saved scores') {
            throw 'Expected delayed guest arrival, retirement and a new checkpoint in order.'
        }
    }
    function Get-TravelGear([string]$action) {
        $log = Get-ChildItem "$project/build/lab/PairHost/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $moves = @(Select-String -LiteralPath $log.FullName -Pattern "^\[Carry\] $action (.+ instance=-?\d+)$")
        if ($moves.Count -lt 3) { throw "Missing $action travel identities." }
        $moves | Select-Object -Last 3 | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object
    }
    function Get-TravelScore([string]$role,[string]$action) {
        $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $scores = @(Select-String -LiteralPath $log.FullName -Pattern "^\[Transit\] $action scores levels=$steps total=(-?\d+)$")
        if ($scores.Count -ne 1) { throw "Missing $action campaign score in $($log.Name)" }
        return $scores[0].Matches[0].Groups[1].Value
    }
    $scoresBefore = @{}
    $checkpoints = @{}
    $snapshots = @{}
    $saved = @(Get-TravelGear 'Saved')
    foreach ($role in @('Host','Guest')) {
        $scoresBefore[$role] = Get-TravelScore $role 'Saved'
        $profile = "$project/build/lab/Pair$role/profiles/$write/coop"
        $folder = if ($role -eq 'Host') { "$profile/slot-1/transit" } else { "$profile/transit" }
        $files = @(Get-ChildItem -LiteralPath $folder -File -Filter '*.json')
        if ($files.Count -ne 1 -or $files[0].BaseName -notmatch '^[a-fA-F0-9]{32}$') {
            throw "Expected one completed $role checkpoint."
        }
        $data = Get-Content -LiteralPath $files[0].FullName -Raw | ConvertFrom-Json
        # Non-raid stage word: five room flags, five size bits, six Shuffle settings.
        $mask = $data.RoomEligibility
        if (($data.Version -isnot [int] -and $data.Version -isnot [long]) -or $data.Version -ne 4 -or
            ($mask -isnot [int] -and $mask -isnot [long]) -or $mask -lt 0 -or $mask -gt 65535 -or
            (($mask -shr 5) -band 31) -notin (@(0) + 5..30) -or
            $data.RescueRoomEligible -isnot [bool] -or $data.RescueRoomEligible -ne (($mask -band 1) -ne 0)) {
            throw "Expected a v4 $role checkpoint with a five-bit room mask and matching rescue boolean."
        }
        if ($data.Stage -ne $steps -or $data.Host -isnot [bool] -or $data.Host -ne ($role -eq 'Host') -or
            [guid]$data.Transition -ne [guid]::ParseExact($files[0].BaseName,'N')) {
            throw "Unexpected $role checkpoint stage, role or transition key."
        }
        $checkpoints[$role] = $files[0]
        $snapshots[$role] = $data
        if ($role -eq 'Host') { $hostMask = $mask }
        elseif ($mask -ne $hostMask -or $files[0].BaseName -ne $checkpoints.Host.BaseName) {
            throw 'Host and guest disagree on the transition or room eligibility mask.'
        }
    }
    function Get-TravelStreams([guid]$Profile,[bool]$Applied) {
        $log = Get-ChildItem "$project/build/lab/PairHost/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $lines = @(Get-Content -LiteralPath $log.FullName)
        $events = @($lines -cmatch "^\[Transit\] Trial streams step=$steps ")
        $key = ([guid]$checkpoints.Host.BaseName).ToString('N')
        $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
        $expected = "[Recomp] user data folder (-recomp-userdata): $project/build/lab/PairHost/profiles/$Profile"
        if ($paths.Count -ne 1 -or $paths[0].Replace('\','/') -cne $expected.Replace('\','/') -or $events.Count -ne 1 -or
            $events[0] -cnotmatch "^\[Transit\] Trial streams step=$steps key=$key host=([0-9A-F]{32}) guest=([0-9A-F]{32}) leases=([1-9]\d*) applied=$Applied$") {
            throw 'Missing unique trial stream evidence.'
        }
        return @{ Local=$Matches[1]; Remote=$Matches[2]; Leases=[int]$Matches[3] }
    }
    $priorStreams = Get-TravelStreams $write $false
    Write-Host "PASS both v4 checkpoints agree on room eligibility mask=$hostMask."
    if ($DelayedArrival) {
        Write-Host 'PASS next Load retired the delayed guest checkpoint before staging the third facility.'
    }
    $originalHash = if ($MissingGuest) { (Get-FileHash -LiteralPath $checkpoints.Host.FullName -Algorithm SHA256).Hash }
    if ($InterruptedPeer) {
        # Only the write fixture created above is changed. Back up the
        # staged state so the restore must preserve its exact name and bytes.
        $file = $checkpoints[$InterruptedPeer]
        $folder = $file.DirectoryName
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        $stagedName = "$($file.BaseName).$hash.json.new"
        Rename-Item -LiteralPath $file.FullName -NewName $stagedName
    }
    & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $write -NewProfile $read
    if ($InterruptedPeer) {
        $restoredFolder = $folder.Replace($write.ToString(),$read.ToString())
        if ((Get-FileHash -LiteralPath "$restoredFolder/$stagedName" -Algorithm SHA256).Hash -ne $hash) {
            throw "The $InterruptedPeer staged checkpoint changed during backup and restore."
        }
        Write-Host "PASS $InterruptedPeer staged checkpoint survived backup and restore."
    }
    $intact = @{}
    if ($Torn) {
        foreach ($role in 'Host','Guest') {
            $f = $checkpoints[$role]
            $source = if ($InterruptedPeer -eq $role) { Join-Path $f.DirectoryName $stagedName } else { $f.FullName }
            $intact[$role] = @{ Path=$source; Hash=(Get-FileHash -LiteralPath $source).Hash; Length=(Get-Item -LiteralPath $source).Length }
            $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            $expected = "[Transit] PASS torn file step=$steps host=$($role -eq 'Host') recovery=False key=$($f.BaseName.ToLowerInvariant()) bytes=$($intact[$role].Length -shr 1)/$($intact[$role].Length)"
            if (@(Get-Content $log.FullName | Where-Object { $_ -ceq $expected }).Count -ne 1) { throw "Missing $role incomplete write evidence." }
        }
        $env:RETUBED_COOP_TRIAL_TORN = $read.ToString('D')
    }
    $env:RETUBED_COOP_TRIAL_TRANSIT = 'read'
    if ($Uploads) { $env:RETUBED_COOP_TRIAL_UPLOAD = 'read' }
    $env:RETUBED_COOP_TRIAL_SEED = '98765'
    $env:RETUBED_COOP_TRIAL_TRAVEL_HEALTH = $read.ToString('D')
    $env:RETUBED_COOP_TRIAL_MISSING_GUEST = if ($MissingGuest) { $read.ToString('D') } else { $null }
    Write-Host "Recovery profile $read"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -ResumeCampaign -Session $read -FacilityShuffle:$FacilityShuffle
    if ($FacilityShuffle) {
        if ((Get-ShuffledTransition $read 'Resuming') -cne $transition) {
            throw 'Shuffle recovery changed the transition, destination or level seed.'
        }
        Write-Host "PASS both peers recovered the original shuffled destination at step $steps."
    }
    foreach ($role in @('Host','Guest')) {
        $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $lines = Get-Content -LiteralPath $log.FullName
        $key = [guid]::ParseExact($checkpoints[$role].BaseName,'N')
        $profile = "$project/build/lab/Pair$role/profiles/$read"
        if ($Torn) {
            $original = $intact[$role]
            $expected = "[Transit] PASS torn file step=$steps host=$($role -eq 'Host') recovery=True key=$($key.ToString('N')) bytes=$($original.Length -shr 1)/$($original.Length)"
            if (@($lines -ceq $expected).Count -ne 1 -or (Get-FileHash -LiteralPath $original.Path).Hash -cne $original.Hash) {
                throw "Missing $role recovery interruption proof or altered source."
            }
            Write-Host "PASS $role refused partial write and interrupted promotion, source unchanged."
        }
        Assert-TravelReader $role $lines $profile $key $steps $snapshots[$role] ($InterruptedPeer -eq $role) $originalHash
        if ($InterruptedPeer -eq 'Guest' -and $role -eq 'Guest') {
            & "$PSScriptRoot/VerifyTransitReplay.ps1" -Lines $lines -Key $key -Hash $hash -Mask $hostMask -Stage $steps -Profile $read
        }
        if ((Get-TravelScore $role 'Restored') -ne $scoresBefore[$role]) {
            throw "Changed $role campaign score after restart."
        }
        Write-Host "PASS $role recovered original campaign score $($scoresBefore[$role])"
        $root = "$project/build/lab/Pair$role/profiles/$read/coop"
        if (@(Get-ChildItem $root -Recurse -File | Where-Object { $_.Directory.Name -eq 'transit' }).Count) {
            throw 'Recovered checkpoint remained active.'
        }
    }
    if ($MissingGuest) { Write-Host 'PASS empty Hub roster refused before recovery with the original guest.' }
    $currentStreams = Get-TravelStreams $read $true
    $streams = @($priorStreams.Local,$priorStreams.Remote,$currentStreams.Local,$currentStreams.Remote)
    if (@($streams | Sort-Object -Unique).Count -ne 4 -or
        $priorStreams.Leases -lt 3 -or $currentStreams.Leases -ne $priorStreams.Leases) {
        throw 'Expected two fresh streams and all original guest leases.'
    }
    Write-Host 'PASS both streams changed and deferred health applied once to each player.'
    $restored = @(Get-TravelGear 'Restored')
    if (Compare-Object $saved $restored) { throw 'Shared gear changed across restart.' }
    if ($ThirdFacility) {
        $hostLab = "$project/build/lab/PairHost"
        $log = Get-ChildItem "$hostLab/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        & "$PSScriptRoot/VerifyRunHistory.ps1" -Session $read -HostLog $log.FullName -Stage 2
    }
    Write-Host 'PASS inter-facility restart from isolated campaign data.'
} finally {
    $env:RETUBED_COOP_TRIAL_UPLOAD = $oldUploads
    $env:RETUBED_COOP_TRIAL_TORN = $oldTorn
    $env:RETUBED_COOP_TRIAL_MISSING_GUEST = $oldMissingGuest
    $env:RETUBED_COOP_TRIAL_TRAVEL_HEALTH = $oldHealth
    $env:RETUBED_COOP_TRIAL_TRANSIT = $old
    $env:RETUBED_COOP_TRIAL_SEED = $seed
    $env:RETUBED_COOP_TRIAL_NEXT = $next
    $env:RETUBED_COOP_TRIAL_CHAIN = $chain
    $env:RETUBED_COOP_TRIAL_DELAY_ARRIVAL = $delay
}
