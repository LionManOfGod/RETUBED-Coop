# Only the shared pistol evidence. GuestRestart checks the private loadout, shutdown,
# fresh-process timing, complete summaries and the original buyer's account separately.
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateCount(3,3)][IO.FileInfo[]]$Logs,[guid]$Profile)
$ErrorActionPreference = 'Stop'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$peers = @()
$identities = @()
for ($i=0; $i -lt 3; $i++) {
    $role = if ($i) { 'Guest' } else { 'Host' }
    $text = @(Get-Content -LiteralPath $Logs[$i].FullName)
    $profileLine = @($text -cmatch '^\[Recomp\] user data folder ')
    if ($profileLine.Count -ne 1 -or $profileLine[0] -cnotmatch "^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]Pair$role[\\/]profiles[\\/]([a-fA-F0-9-]{36})$") {
        throw 'Missing shared-hand profile.'
    }
    $identities += [guid]::ParseExact($Matches[1],'D')
    $expectedFolder = [IO.Path]::GetFullPath("$lab/Pair$role/profiles/$($identities[$i])")
    if ($profileLine[0] -ne "[Recomp] user data folder (-recomp-userdata): $expectedFolder") {
        throw 'Unexpected shared-hand profile root.'
    }
    $generated = @($text -cmatch '^\[Campaign\] Generated seed=')
    if ($generated.Count -ne 1 -or $generated[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=extref://footlong\.base/FLevel_Bunker1_UpperReach rooms=[1-9]\d* layout=(?!00000000)[A-F0-9]{8}$' -or
        [array]::IndexOf($text,$profileLine[0]) -ge [array]::IndexOf($text,$generated[0]) -or
        ($i -gt 0 -and $generated[0] -cne $layout)) { throw 'Missing shared-hand facility agreement.' }
    $layout = $generated[0]
    if ($text -match '\[BuyerDraw\]|\[Tube\] (?:Stored guest pack|Shared pack|PASS)|\[Rejoin\] PASS (?:native pocket waiting|host pickup)|\[Disconnect\] Dropped wearable|\[(?:Trade|TradePark|HandReturn)\] (?:FAIL|ERROR)' -or
        ($i -ne 2 -and $text -match '\[Disconnect\] Restored personal') -or
        ($i -eq 2 -and $text -match '\[Trade(?:Park)?\]')) { throw 'Unexpected hand trial activity.' }
    if ($text -match "^Can't add component to object that is being destroyed\." -or
        $text -match '^\s+at Footlong\.(Throwable\.(Throw|GetFinalThrowVelocity)|VirtualJoint\.ResetToLockedPose|Content\.VisualEffectDef\.ReleasePrefab)\s*\(') {
        throw 'Unexpected shared-hand cleanup failure.'
    }
    $peers += ,$text
}
if ([guid]::Empty -in $identities -or $identities[0] -ne $identities[1] -or $identities[2] -eq $identities[0] -or
    ($PSBoundParameters.ContainsKey('Profile') -and $Profile -ne $identities[0])) { throw 'Wrong shared-hand profiles.' }

$server,$writer,$reader = $peers
$stages = @($server -cmatch '^\[TradePark\] PASS \w+ owner=')
$expected = 'hub','restored','held','parked','returned'
if ($stages.Count -ne $expected.Count) { throw 'Missing or repeated shared-hand stage.' }
for ($i=0; $i -lt $expected.Count; $i++) {
    $pattern = '^\[TradePark\] PASS ' + $expected[$i] + ' owner=([1-9]\d*) seed=(-?[1-9]\d*) id=([1-9]\d*) epoch=([1-9]\d*) fingerprint=([A-F0-9]{64})$'
    if ($stages[$i] -cnotmatch $pattern) { throw 'Invalid shared-hand stage.' }
    $buyer,$seed,$item,$epoch,$hash = $Matches[1..5]
    $null = [uint64]$buyer
    $null = [int]$seed
    $null = [uint32]$item
    $null = [uint32]$epoch
    if (!$i) {
        $owner,$original,$hubId,$hubEpoch,$assembly = $buyer,$seed,$item,$epoch,$hash
    } else {
        if ($owner -cne $buyer -or $original -cne $seed -or $assembly -cne $hash) { throw 'Changed buyer or loaded pistol.' }
        if ($i -eq 1) { $id,$lease = $item,$epoch }
        if ($id -cne $item -or $lease -cne $epoch) { throw 'Changed facility hand lease.' }
    }
}
$gap = @($server -cmatch '\[Rejoin\] fresh process ')
if ($gap.Count -ne 1 -or $gap[0] -cnotmatch '^\[Info\s+:Multiplayer by LionManOfGod\] \[Rejoin\] fresh process gapMs=(\d+) routes=1$' -or
    [long]$Matches[1] -lt 3000 -or [long]$Matches[1] -ge 30000) { throw 'Expected an early hand return.' }
$personal = @($writer -cmatch '^\[Rejoin\] original pistol ')
if ($personal.Count -ne 1 -or $personal[0] -cnotmatch '^\[Rejoin\] original pistol token=[1-9]\d* content=[1-9]\d* seed=(-?\d+) chamber=' -or
    $Matches[1] -ceq $original) { throw 'Ambiguous private and shared pistol.' }

# Only the reader reconstructs the private loadout. Never accept a second
# personal copy of the traded gun, even if both weapons share a catalog ID.
$privateSeed = $Matches[1]
$restored = @($reader -cmatch '^\[Disconnect\] Restored personal')
if ($restored.Count -ne 4 -or $restored -match " seed=$original( |$)" -or
    @($restored -cmatch "^\[Disconnect\] Restored personal M1911A1 seed=$privateSeed chamber=[1-9]\d* rounds=3 mounts=1$").Count -ne 1 -or
    @($restored -cmatch '^\[Disconnect\] Restored personal M1911A1_7rd_Magazine seed=-?[1-9]\d* chamber= rounds=[25] mounts=$').Count -ne 2 -or
    @($restored -cmatch '^\[Disconnect\] Restored personal MetalContainer_Small seed=-?[1-9]\d* chamber= rounds= mounts=$').Count -ne 1) {
    throw 'Unexpected hand trial activity in private reconstruction.'
}

# The registered pistol and its private counterpart share a catalog entry.
# The checkpoint's native instance must belong to the paid purchase.
$catalog = [regex]::Match($personal[0],' content=([1-9]\d*) ').Groups[1].Value
$carry = @(
    $stages[0]
    "[Carry] Saved Right content=$catalog parts=3 instance=$original"
    '[Carry] PASS durable travel checkpoint count=1'
    $layout
    '[Carry] PASS durable travel debit'
    "[Carry] Restored Right content=$catalog parts=3 instance=$original"
    $stages[1]
    "[Carry] Released $id side=Right age=0 allowed=True right=0/0"
)
$travel = @($server -match '\[Carry\]|\[TradePark\] PASS (?:hub|restored) owner=|\[Campaign\] Generated seed=')
if ($travel.Count -ne $carry.Count -or (Compare-Object $carry $travel -CaseSensitive -SyncWindow 0) -or
    $writer -match '\[Carry\]' -or $reader -match '\[Carry\]') {
    throw 'Invalid shared-hand travel checkpoint or debit.'
}

$grip = "id=$id epoch=$lease hand=Right"
$wait = "[HandReturn] PASS waiting $grip"
$done = '[Rejoin] PASS live facility tracking resumed.'
$timing = @($server -cmatch '^\[GripDeadline\]')
if ($timing.Count -ne 2 -or $timing[0] -cnotmatch "^\[GripDeadline\] PASS signed return id=$id ms=(\d{1,3})$" -or
    [int]$Matches[1] -gt 750 -or $timing[1] -cne "[GripDeadline] PASS released once id=$id epoch=$([long]$lease+1)") {
    throw 'Missing or invalid signed grip timing and single release.'
}
$proof = @()
$proof += ,@(
    '[Trade] PASS reopened both accounts and matched all three weapon parts'
    '[TradePark] PASS locked withdrawal preserved both accounts and all shared roots.'
    "[TradePark] PASS withdrawal retry id=$hubId seed=$original"
    "[TradePark] PASS host right grip id=$hubId epoch=$hubEpoch"
    $stages[0]
    $layout
    $stages[1..3]
    ($gap[0] -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] ','')
    $wait
    $timing[0]
    "[HandReturn] PASS rebound $grip"
    $stages[4]
    $carry[-1]
    $timing[1]
    $done
)
$proof += ,@(
    '[Trade] PASS loaded magazine, live chamber and suppressor preview'
    "[TradePark] PASS guest right grip id=$hubId epoch=$hubEpoch"
    $layout
    '[Rejoin] Saved guest return ticket.'
    "[HandReturn] PASS writer $grip"
    '[Rejoin] PASS quitting original guest.'
)
$proof += ,@(
    $layout
    '[Rejoin] Saved guest return ticket.'
    '[Rejoin] Restored guest position and health.'
    $wait
    "[HandReturn] PASS following $grip"
    '[Rejoin] PASS preserved guest damage and retained equipment.'
    $done
)
$eventPattern = '\[GripDeadline\]|\[Carry\] Released |\[HandReturn\]|\[Trade(?:Park)?\] PASS |\[Campaign\] Generated seed=|\[Rejoin\] (?:fresh process |Saved guest return ticket|Restored guest position|PASS (?:live facility|quitting original|preserved guest damage))'
for ($i=0; $i -lt 3; $i++) {
    $actual = @($peers[$i] -match $eventPattern -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] (?=\[Rejoin\])','')
    if ($actual.Count -ne $proof[$i].Count -or (Compare-Object $proof[$i] $actual -CaseSensitive -SyncWindow 0)) {
        throw "Invalid shared-hand event order or identity on peer $i."
    }
}
Write-Host "PASS same right-hand purchase after a fresh guest process, id=$id epoch=$lease."
$identities[0]
