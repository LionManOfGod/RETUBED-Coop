[CmdletBinding()]
param([switch]$ThirdFacility,[switch]$DelayedArrival,[ValidateSet('Host','Guest')][string]$InterruptedPeer,
    [switch]$FacilityShuffle,[switch]$Uploads)
if ($DelayedArrival) { $ThirdFacility = [switch]$true }
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$chain = $env:RETUBED_COOP_TRIAL_CHAIN
$delay = $env:RETUBED_COOP_TRIAL_DELAY_ARRIVAL
$steps = if ($ThirdFacility) { 2 } else { 1 }
$old = $env:RETUBED_COOP_TRIAL_TRANSIT
$oldUploads = $env:RETUBED_COOP_TRIAL_UPLOAD
$seed = $env:RETUBED_COOP_TRIAL_SEED
$next = $env:RETUBED_COOP_TRIAL_NEXT
$write = [guid]::NewGuid()
$read = [guid]::NewGuid()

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
            @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.12\.0\]$').Count -ne 1 -or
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
                '[Info   :RETUBED Co-op] PASS whole party reached next facility'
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
    $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
    $env:RETUBED_COOP_TRIAL_NEXT = '1'
    $env:RETUBED_COOP_TRIAL_CHAIN = [int]$ThirdFacility.IsPresent
    $env:RETUBED_COOP_TRIAL_DELAY_ARRIVAL = [int]$DelayedArrival.IsPresent
    $env:RETUBED_COOP_TRIAL_TRANSIT = 'write'
    if ($Uploads) { $env:RETUBED_COOP_TRIAL_UPLOAD = 'write' }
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
        $mask = $data.RoomEligibility
        if (($data.Version -isnot [int] -and $data.Version -isnot [long]) -or $data.Version -ne 4 -or
            ($mask -isnot [int] -and $mask -isnot [long]) -or $mask -lt 0 -or $mask -gt 31 -or
            $data.RescueRoomEligible -isnot [bool] -or $data.RescueRoomEligible -ne (($mask -band 1) -ne 0)) {
            throw "Expected a v4 $role checkpoint with a five-bit room mask and matching rescue boolean."
        }
        if ($data.Stage -ne $steps -or $data.Host -isnot [bool] -or $data.Host -ne ($role -eq 'Host') -or
            [guid]$data.Transition -ne [guid]::ParseExact($files[0].BaseName,'N')) {
            throw "Unexpected $role checkpoint stage, role or transition key."
        }
        $checkpoints[$role] = $files[0]
        if ($role -eq 'Host') { $hostMask = $mask }
        elseif ($mask -ne $hostMask -or $files[0].BaseName -ne $checkpoints.Host.BaseName) {
            throw 'Host and guest disagree on the transition or room eligibility mask.'
        }
    }
    Write-Host "PASS both v4 checkpoints agree on room eligibility mask=$hostMask."
    if ($DelayedArrival) {
        Write-Host 'PASS next Load retired the delayed guest checkpoint before staging the third facility.'
    }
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
    $env:RETUBED_COOP_TRIAL_TRANSIT = 'read'
    if ($Uploads) { $env:RETUBED_COOP_TRIAL_UPLOAD = 'read' }
    $env:RETUBED_COOP_TRIAL_SEED = '98765'
    Write-Host "Recovery profile $read"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -ResumeCampaign -Session $read -FacilityShuffle:$FacilityShuffle
    if ($FacilityShuffle) {
        if ((Get-ShuffledTransition $read 'Resuming') -cne $transition) {
            throw 'Shuffle recovery changed the transition, destination or level seed.'
        }
        Write-Host "PASS both peers recovered the original shuffled destination at step $steps."
    }
    foreach ($role in @('Host','Guest')) {
        if ($InterruptedPeer) {
            $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            $proof = @(Select-String -LiteralPath $log.FullName -SimpleMatch "[Transit] Recovered verified staged checkpoint step=$steps host=$($role -eq 'Host')")
            if ($proof.Count -ne [int]($InterruptedPeer -eq $role)) { throw "Unexpected $role staged recovery count." }
            if ($InterruptedPeer -eq 'Guest' -and $role -eq 'Guest') {
                & "$PSScriptRoot/VerifyTransitReplay.ps1" -Lines (Get-Content -LiteralPath $log.FullName) `
                    -Key ([guid]$checkpoints.Guest.BaseName) -Hash $hash -Mask $hostMask -Stage $steps -Profile $read
            }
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
    $env:RETUBED_COOP_TRIAL_TRANSIT = $old
    $env:RETUBED_COOP_TRIAL_SEED = $seed
    $env:RETUBED_COOP_TRIAL_NEXT = $next
    $env:RETUBED_COOP_TRIAL_CHAIN = $chain
    $env:RETUBED_COOP_TRIAL_DELAY_ARRIVAL = $delay
}
