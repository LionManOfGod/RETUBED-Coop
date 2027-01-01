[CmdletBinding()]
param(
    # Archived logs in host, guest and optional third observer order.
    [switch]$ThirdObserver,
    [switch]$BurstPayment,
    [ValidateCount(2,3)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs,
    # Only for archived pairs recorded before the host observer existed.
    [switch]$AllowLegacyReplay
)
$ErrorActionPreference = 'Stop'
if ($BurstPayment -and !$ThirdObserver) { throw 'Burst payment needs a third observer.' }
if ($ReplayLogs -and $ReplayLogs.Count -ne (2+[int]$ThirdObserver.IsPresent)) { throw 'Wrong number of replay logs.' }
if ($ThirdObserver -and $AllowLegacyReplay) { throw 'Observer proof requires current logs.' }
if ($AllowLegacyReplay -and !$ReplayLogs) { throw 'Legacy evidence requires -ReplayLogs.' }
$project = Split-Path -Parent $PSScriptRoot
if (!$PSBoundParameters.ContainsKey('ReplayLogs')) {
    . "$PSScriptRoot/SoloGuard.ps1"
    $install = Split-Path -Parent (Split-Path -Parent $project)
    if ($env:RETUBED_ROOT) { $install = (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path }
    $roots = @(Get-SoloRoots -InstallRoot $install)
    $session = [guid]::NewGuid()
    $settings = @{}
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) { $settings[$entry.Name] = $null }
    $settings.RETUBED_COOP_TRIAL_SEED = '-2000510018'
    $settings.RETUBED_COOP_TRIAL_DISCONNECT = '1'
    $settings.RETUBED_COOP_TRIAL_HAND_STACK = '1'
    $settings.RETUBED_COOP_TRIAL_REPAIR = '3'
    $settings.RETUBED_COOP_TRIAL_OUTFIT_LOSS = '1'
    if ($BurstPayment) { $settings.RETUBED_COOP_TRIAL_BURST_PAYMENT = '1' }
    $prior = @{}
    try {
        foreach ($key in $settings.Keys) {
            $prior[$key] = [Environment]::GetEnvironmentVariable($key)
            if ($null -eq $settings[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$settings[$key]) }
        }
        $started = Get-Date
        Invoke-SoloGuard -Roots $roots -Action {
            $extra=@{}
            if ($ThirdObserver) { $extra.ThirdObserver=$true }
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session @extra
        }
    } finally {
        foreach ($key in $prior.Keys) {
            if ($null -eq $prior[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
        }
    }
} elseif (!$ReplayLogs) { throw 'Supply host and guest filenames.' }

$roles=@('Host','Guest')
if ($ThirdObserver) { $roles+='Observer' }
$logs=@{}
foreach ($role in $roles) {
    $folder = "$project/build/lab/Pair$role/logs"
    if ($ReplayLogs) {
        $log = Get-Item -LiteralPath (Join-Path $folder $ReplayLogs[[array]::IndexOf($roles,$role)])
    } else {
        $log = Get-ChildItem -LiteralPath $folder -File -Filter 'player_*.log' |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (!$log -or $log.LastWriteTime -lt $started) { throw "Missing fresh $role log." }
    }
    $lines = @(Get-Content -LiteralPath $log.FullName)
    $profile = @($lines -match '^\[Recomp\] user data folder ')
    if ($profile.Count -ne 1 -or $profile[0] -notmatch "^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]Pair$role[\\/]profiles[\\/]([a-f0-9-]{36})$") {
        throw "Missing isolated $role profile."
    }
    $id = [guid]::ParseExact($Matches[1],'D')
    if ($ReplayLogs -and $role -eq 'Host') { $session = $id }
    if ($id -eq [guid]::Empty -or $session -ne $id) { throw "Wrong $role trial session $id." }
    $summary = @(Get-Content -LiteralPath "$($log.FullName).summary.txt")
    if ($summary.Count -lt 3 -or (Split-Path -Leaf $summary[0]) -ne $log.Name -or
        $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        @($lines -match 'PASS campaign layout agreement and facility tracking').Count -ne 1 -or
        @($lines -match 'PASS Hub capture with independent desktop peer').Count -ne 1 -or
        @($lines -match '^\[(Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\[Disconnect\] Declined gear drop').Count) {
        throw "Incomplete or failed $role trial in $($log.Name)."
    }
    Write-Host "$role $($log.Name) session $session"
    if (!$ThirdObserver -and ($lines -match '^\[Third\]')) { throw 'Unexpected observer markers in pair mode.' }
    $logs[$role]=$lines
}

$peer=$logs.Guest
$authority=$logs.Host
foreach ($marker in 'PASS held two coins in right hand.', 'Suppressing direct outfit for repair trial.',
    'PASS retained only the offline coin.', 'PASS removed guest pistol assembly.', 'PASS removed guest backpack magazine.') {
    if (@($peer -cmatch ([regex]::Escape($marker)+'$')).Count -ne 1) { throw "Missing or repeated $marker" }
}
$coins = @($peer -cmatch '^\[Stack\] \S+ seed=-?\d+ offline=(True|False) simple=True$')
if ($coins.Count -ne 3) { throw 'Expected two hand coins and one offline addition.' }
$items = @{ pistol='M1911A1'; mag='M1911A1_7rd_Magazine' }
$seeds = @{}
foreach ($i in 0..2) {
    if ($coins[$i] -cnotmatch '^\[Stack\] (\S+) seed=(-?\d+) offline=(True|False) simple=True$' -or
        [bool]::Parse($Matches[3]) -ne ($i -eq 2)) { throw 'Wrong order of hand and offline stack additions.' }
    $name = @('first','second','offline')[$i]
    $items[$name] = $Matches[1]
    $seeds[$name] = $Matches[2]
}
if (@($seeds.Values | Sort-Object -Unique).Count -ne 3) { throw 'Duplicate coin seed.' }

# Require consecutive updates with the same four objects. The first two
# lose both outfit copies, the third is missing three records despite its
# backup, and subsequent backups must recover the two suppressed records.
$batches = @($peer -cmatch '^\[OutfitLoss\] batch=')
if ($batches.Count -lt 4) { throw 'Missing recovery after the loss burst.' }
$tokens = @{}
$lost = @()
$recovered = @()
for ($i=0; $i -lt $batches.Count; $i++) {
    if ($batches[$i] -cnotmatch '^\[OutfitLoss\] batch=(\d+) seq=(\d+) primary=False backup=(True|False)$' -or
        [int]$Matches[1] -ne $i+1 -or [bool]::Parse($Matches[3]) -ne ($i -ge 2)) {
        throw "Wrong outfit omission in batch $($i+1)."
    }
    $seq = [long]$Matches[2]
    if ($i -gt 0 -and $seq -ne $previous+1) { throw "Missing outfit proof before $seq." }
    $previous = $seq
    if ($i -lt 2) { $lost += $seq }
    if ($i -eq 3) { $burstSeq = $seq }
    if ($i -ge 3 -and (!$BurstPayment -or $i -ge 5)) { $recovered += $seq }
    foreach ($name in 'first','second','pistol','mag') {
        $record = @($peer -cmatch "^\[OutfitLoss\] seq=$seq role=$name ")
        $direct = $name -eq 'second' -or ($name -eq 'first' -and $i -ge 3)
        if ($BurstPayment -and $i -in 3,4) { $direct=$false }
        if ($record.Count -ne 1 -or $record[0] -cnotmatch "token=([1-9]\d*) seed=(-?\d+) direct=$direct$") {
            throw "Wrong direct record for $name at $seq."
        }
        if (!$i) {
            $tokens[$name] = $Matches[1]
            if (!$seeds.ContainsKey($name)) { $seeds[$name] = $Matches[2] }
        }
        if ($tokens[$name] -ne $Matches[1] -or $seeds[$name] -ne $Matches[2]) {
            throw "Changed $name identity at $seq."
        }
    }
}
if (@($tokens.Values | Sort-Object -Unique).Count -ne 4) { throw 'Expected four distinct tokens.' }
$receipt = $null
foreach ($name in 'pistol','mag','first','second','offline') {
    $prefix = [regex]::Escape("[Disconnect] Restored personal $($items[$name]) seed=$($seeds[$name]) ")
    $drops = @($authority -cmatch "^$prefix")
    if ($name -eq 'offline') {
        if ($drops.Count) { throw 'Host duplicated the offline addition.' }
        continue
    }
    if ($drops.Count -ne 1 -or ($name -eq 'pistol' -and $drops[0] -cnotmatch ' chamber=[1-9]\d* rounds=3 mounts=1$') -or
        ($name -eq 'mag' -and $drops[0] -cnotmatch ' chamber= rounds=2 ')) { throw "Wrong native $name drop." }
    $clear = @($peer -cmatch "^\[OutfitLoss\] cleared seq=\d+ token=$($tokens[$name])$")
    if ($clear.Count -ne 1 -or $clear[0] -cnotmatch 'seq=(\d+) ' -or $recovered -notcontains [long]$Matches[1]) {
        throw "Missing exact recovery receipt for $name."
    }
    if (!$receipt) { $receipt = $Matches[1] }
    if ($receipt -ne $Matches[1]) { throw 'Guest cleared objects from different outfits.' }
}
$received = @($authority -cmatch '^\[OutfitLoss\] received')
if (@($peer -cmatch '^\[OutfitLoss\] received').Count) { throw 'Unexpected guest outfit observer.' }
if (!$received.Count -and $AllowLegacyReplay) {
    Write-Warning 'Legacy replay lacks independent host outfit reception evidence. Belt release and reconnection are not verified.'
} else {
    $player = $null
    $confirmed = 0
    foreach ($line in $received) {
        if ($line -cnotmatch '^\[OutfitLoss\] received seq=(\d+) stamp=(\d+) rightStack=(\d+) player=([1-9]\d*)$') {
            throw "Malformed host outfit marker $line"
        }
        if (!$player) { $player = $Matches[4] }
        if ($player -ne $Matches[4]) { throw 'Host observed multiple guest identities.' }
        $seq = [long]$Matches[1]
        if ($lost -contains $seq) { throw "Host accepted suppressed outfit $seq." }
        if ($seq -eq [long]$receipt) {
            if ($Matches[3] -ne '2') { throw "Host received the wrong hand stack at $receipt." }
            $receiptStamp=$Matches[2]
            $confirmed++
        }
    }
    if ($confirmed -ne 1) { throw "Expected exactly one host outfit at recovery sequence $receipt." }
    Write-Host "PASS host missed $($lost -join ', ') and accepted the hand pair at $receipt"

    # The physical belt lease is independent of personal item drop receipts.
    $info = '^\[Info\s+:Multiplayer by LionManOfGod\] '
    $steps = @(
        ($info + 'Keeping disconnected avatar in level\.$')
        '^\[Disconnect\] PASS retained avatar and released physical belt item at 30 seconds\.$'
        ($info + 'Reconnected to standing avatar\.$')
        ($info + 'PASS verified new guest endpoint on reconnect\.$')
        ($info + 'PASS avatar expiry and recovery after interrupted tracking$')
    )
    $last = -1
    foreach ($step in $steps) {
        $hits = @($authority -cmatch $step)
        if ($hits.Count -ne 1 -or [array]::IndexOf($authority,$hits[0]) -le $last) {
            throw "Missing, repeated or out-of-order host recovery marker $step"
        }
        $last = [array]::IndexOf($authority,$hits[0])
    }
    Write-Host 'PASS physical belt release at 30 seconds and standing avatar recovery on a new endpoint'
}
if ($BurstPayment) {
    $sent = @($peer -cmatch '^\[Burst\]')
    $payments = @($authority -cmatch '^\[Burst\]')
    if ($sent.Count -ne 1 -or $sent[0] -cne "[Burst] submitted seq=$burstSeq balance=100" -or
        $payments.Count -ne 3 -or $payments[0] -cnotmatch "^\[Burst\] interrupted owner=$player request=(\d+) seq=$burstSeq current=([1-9]\d*,[1-9]\d*)$") {
        throw 'Missing interrupted payment at the four-record loss.'
    }
    $request = $Matches[1]
    $current = $Matches[2] -split ','
    if ($current[0] -eq $current[1]) { throw 'Repeated token before retry.' }
    foreach ($token in $current) {
        if (@($authority -cmatch "^\[Third\] drop owner=$player seq=$receipt index=\d+ token=$token$").Count -ne 1) {
            throw 'Unexpected unaffected equipment at interruption.'
        }
    }
    foreach ($token in $tokens.Values) {
        if ($token -in $current) { throw "Unexpected current token $token before retry." }
    }
    if ($payments[1] -cne "[Burst] paid owner=$player request=$request balance=50" -or
        $payments[2] -cne "[Burst] reconciled owner=$player request=$request balance=50") {
        throw 'Expected one persisted debit for the interrupted request.'
    }
    Write-Host "PASS four missing records at $burstSeq and exactly one persisted debit on retry"
}
if ($ThirdObserver) {
    & "$PSScriptRoot/VerifyThirdOutfit.ps1" -Logs $logs -Session $session -Sequence $receipt -Stamp $receiptStamp -Owner $player -Tokens $tokens
}
$missing = if ($BurstPayment) { 'four' } else { 'three' }
Write-Host "PASS $($batches.Count) consecutive native outfits, $missing missing records, recovered pistol, magazine and hand pair at $receipt"
