[CmdletBinding()]
param(
    [switch]$ForeignMagazine,
    [switch]$RetryCartridge,
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs,
    [switch]$RequireLoose,
    [switch]$LooseReconnect
)
$ErrorActionPreference = 'Stop'
if ($RetryCartridge -and !$ForeignMagazine) { throw 'Cartridge retry requires -ForeignMagazine.' }
if ($LooseReconnect -and $ForeignMagazine) { throw 'Choose either the loose round or the foreign magazine.' }
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
. "$PSScriptRoot/SoloGuard.ps1"

if (!$PSBoundParameters.ContainsKey('ReplayLogs')) {
    $sessionId = [guid]::NewGuid()
    $known = @{}
    foreach ($side in 'Host','Guest') {
        $location = "$lab/Pair$side"
        if (Test-Path -LiteralPath "$location/profiles/$sessionId") { throw 'Primer profile already exists.' }
        if (Test-Path -LiteralPath "$location/logs") {
            foreach ($log in Get-ChildItem -LiteralPath "$location/logs" -File -Filter 'player_*.log') {
                $known[$log.FullName] = $true
            }
        }
    }
    $roots = @(Get-SoloRoots -InstallRoot (Split-Path -Parent (Split-Path -Parent $project)))
    $prior = @{}
    $settings = @{
        RETUBED_COOP_TRIAL_SEED = '-2000510018'
        RETUBED_COOP_TRIAL_DISCONNECT = '1'
        RETUBED_COOP_TRIAL_GUN_GRID = '1'
        RETUBED_COOP_TRIAL_HARNESS = '1'
        RETUBED_COOP_TRIAL_DRAW_TETHER = '1'
        RETUBED_COOP_TRIAL_PRIMER_SWAP = '1'
    }
    if ($LooseReconnect) { $settings.RETUBED_COOP_TRIAL_LOOSE_RECONNECT = '1' }
    if ($ForeignMagazine) { $settings.RETUBED_COOP_TRIAL_FOREIGN_MAGAZINE = '1' }
    if ($RetryCartridge) { $settings.RETUBED_COOP_TRIAL_RETRY_CARTRIDGE = '1' }
    try {
        foreach ($entry in Get-ChildItem Env:) {
            if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
                $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
                $prior[$entry.Name] = $entry.Value
                [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
            }
        }
        foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,$settings[$key]) }
        Invoke-SoloGuard -Roots $roots -Action {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $sessionId
        }
    } finally {
        foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    }
} elseif (!$ReplayLogs) { throw 'Supply paired archived filenames in host and guest order.' }

$proof = @{}
foreach ($side in 'Host','Guest') {
    $root = [IO.Path]::GetFullPath("$lab/Pair$side")
    if ($ReplayLogs) {
        $log = Get-Item -LiteralPath (Join-Path "$root/logs" $ReplayLogs[[int]($side -eq 'Guest')])
    } else {
        $fresh = @(Get-ChildItem -LiteralPath "$root/logs" -File -Filter 'player_*.log' |
            Where-Object { !$known.ContainsKey($_.FullName) })
        if ($fresh.Count -ne 1) { throw "Expected exactly one fresh $side log." }
        $log = $fresh[0]
    }
    $summary = @(Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3)
    $lines = @(Get-Content -LiteralPath $log.FullName)
    $marker = @($lines -match '^\[Recomp\] user data folder ')
    $prefix = "[Recomp] user data folder (-recomp-userdata): $root\profiles\"
    if ($log.Name -cnotmatch '^player_\d{8}_\d{6}\.log$' -or $summary.Count -ne 3 -or
        $summary[0] -ne $log.FullName -or $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        $marker.Count -ne 1 -or $marker[0] -notmatch ('^'+[regex]::Escape($prefix)+'([a-f0-9-]{36})$') -or
        @($lines -match '^\[(Error|Fatal)\s*:\s*Multiplayer by LionManOfGod\]|^\[Disconnect\] Declined gear drop|^Can''t add component to object that is being destroyed\.').Count -or
        @($lines -match 'PASS campaign layout agreement and facility tracking').Count -ne 1 -or
        @($lines -match 'PASS Hub capture with independent desktop peer').Count -ne 1) { throw "Invalid $side primer evidence." }
    $id = [guid]::ParseExact($marker[0].Substring($prefix.Length),'D')
    if ($ReplayLogs -and $side -eq 'Host') { $sessionId = $id }
    if ($id -eq [guid]::Empty -or $sessionId -ne $id) { throw 'Mismatched primer pair.' }
    $layout = @($lines -cmatch '^\[Campaign\] Generated ')
    if ($layout.Count -ne 1 -or $layout[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=[1-9]\d* layout=(?!00000000)[0-9A-F]{8}$' -or
        ($side -eq 'Guest' -and $layout[0] -cne $hostLayout)) { throw 'Invalid primer campaign layout.' }
    $hostLayout = $layout[0]
    $proof[$side] = $lines
    Write-Host "$side $($log.Name)"
}
$sent = @($proof.Guest -cmatch '^\[Primers\]')
$drop = @($proof.Host -cmatch '^\[Primers\]')
if ($sent.Count -ne 3 -or $drop.Count -ne 1 -or
    $sent[0] -cnotmatch '^\[Primers\] original gun=(-?[1-9]\d*) mag=(-?[1-9]\d*) order=LLS$') {
    throw 'Invalid original primer order or repeated event.'
}
$gunSeed = [int]$Matches[1]
$magSeed = [int]$Matches[2]
$identity = "gun=$gunSeed mag=$magSeed"
$spent = @($proof.Guest -match '^\[Spent\]')
if (@($proof.Host -match '^\[Spent\]').Count -or
    ((!$ReplayLogs -or $spent.Count) -and
        ($spent.Count -ne 1 -or
         $spent[0] -cne "[Spent] PASS roundtrip $identity chamber=spent order=LLS shots=0 original=live" -or
         [Array]::IndexOf($proof.Guest,$spent[0]) -ge [Array]::IndexOf($proof.Guest,$sent[0])))) {
    throw 'Invalid spent chamber roundtrip.'
}
$loose = @($proof.Guest -match '^\[Loose\]')
if (@($proof.Host -match '^\[Loose\]').Count -or
    ((!$ReplayLogs -or $LooseReconnect -or $RequireLoose -or $loose.Count) -and
        ($spent.Count -ne 1 -or $loose.Count -ne 1 -or
         $loose[0] -cne "[Loose] PASS copy $identity spent=ejected live=mag-breech-chamber-loose tail=LS wrappers=2 active=0 shots=0" -or
         [Array]::IndexOf($proof.Guest,$loose[0]) -le [Array]::IndexOf($proof.Guest,$spent[0]) -or
         [Array]::IndexOf($proof.Guest,$loose[0]) -ge [Array]::IndexOf($proof.Guest,$sent[0])))) {
    throw 'Invalid loose cartridge proof.'
}
$spawn = @($proof.Host -cmatch '^\[Disconnect\] Restored personal M1911A1 seed=')
$publish = @($proof.Guest -cmatch '^\[Disconnect\] Sent personal pistol index=')
$draw = '[Disconnect] PASS drawn tether mode=1 index=25'
$deadline = '[Disconnect] PASS retained avatar and released physical belt item at 30 seconds.'
if ($sent[1] -cne "[Primers] offline $identity order=SLL" -or
    $sent[2] -cne "[Primers] PASS retained $identity order=SLL" -or
    $drop[0] -cne "[Primers] PASS dropped $identity order=LLS" -or
    $spawn.Count -ne 1 -or $spawn[0] -cnotmatch "^\[Disconnect\] Restored personal M1911A1 seed=$gunSeed chamber=[1-9]\d* rounds=3 mounts=1$" -or
    $publish.Count -ne 1 -or $publish[0] -cnotmatch "^\[Disconnect\] Sent personal pistol index=\d+ seed=$gunSeed$" -or
    @($proof.Guest -ceq $draw).Count -ne 1 -or
    [Array]::IndexOf($proof.Host,$spawn[0]) -ge [Array]::IndexOf($proof.Host,$drop[0]) -or
    [Array]::IndexOf($proof.Host,$drop[0]) -ge [Array]::IndexOf($proof.Host,$deadline) -or
    [Array]::IndexOf($proof.Guest,$sent[0]) -ge [Array]::IndexOf($proof.Guest,$publish[0]) -or
    [Array]::IndexOf($proof.Guest,$sent[0]) -ge [Array]::IndexOf($proof.Guest,$draw) -or
    [Array]::IndexOf($proof.Guest,$draw) -ge [Array]::IndexOf($proof.Guest,$sent[1]) -or
    [Array]::IndexOf($proof.Guest,$publish[0]) -ge [Array]::IndexOf($proof.Guest,$sent[1]) -or
    @($proof.Guest -ceq '[Disconnect] PASS removed guest pistol assembly.').Count -ne 1 -or
    [Array]::IndexOf($proof.Guest,$sent[1]) -ge [Array]::IndexOf($proof.Guest,'[Disconnect] PASS removed guest pistol assembly.') -or
    [Array]::IndexOf($proof.Guest,$sent[2]) -le [Array]::IndexOf($proof.Guest,'[Disconnect] PASS removed guest pistol assembly.') -or
    @($proof.Host -ceq $deadline).Count -ne 1) {
    throw 'Primer order, native drop, removal or same-seed survivor mismatch.'
}
$moves = @($proof.Guest -match '^\[Cartridge\]')
if (@($proof.Host -match '^\[Cartridge\]').Count -or (!$ForeignMagazine -and $moves.Count)) {
    throw 'Unexpected cartridge evidence.'
}
$physical = @($proof.Guest -match '^\[LooseReconnect\]')
if (@($proof.Host -match '^\[LooseReconnect\]').Count -or (!$LooseReconnect -and $physical.Count)) {
    throw 'Unexpected loose reconnect evidence.'
}
$applied = @($proof.Guest -match '^\[Gear\] Cartridge applied')
if (@($proof.Host -match '^\[Gear\] Cartridge applied').Count -or (!$ForeignMagazine -and !$LooseReconnect -and $applied.Count)) {
    throw 'Unexpected cartridge evidence.'
}
$retries = @($proof.Guest -match '^\[CartridgeRetry\]')
if (@($proof.Host -match '^\[CartridgeRetry\]').Count -or (!$RetryCartridge -and $retries.Count)) {
    throw 'Unexpected cartridge retry evidence.'
}
if ($ForeignMagazine -or $LooseReconnect) {
    $probe = "[Cartridge] PASS preflight $identity original=LS replacement=LSLL controls=ok"
    $done = "[Cartridge] PASS consumed $identity moved=1 replacement=SLL retry=unchanged"
    if ($LooseReconnect) {
        $moves = $physical
        $probe = "[LooseReconnect] PASS preflight $identity original=LS wrappers=2 replacement=SLL"
        $done = "[LooseReconnect] PASS consumed $identity moved=1 twin=untouched replacement=SLL"
    }
    $clear = [Array]::IndexOf($proof.Guest,'[Disconnect] PASS removed guest pistol assembly.')
    if ($moves.Count -ne 2 -or
        $moves[0] -cne $probe -or $moves[1] -cne $done -or
        [Array]::IndexOf($proof.Guest,$moves[0]) -le [Array]::IndexOf($proof.Guest,$sent[1]) -or
        [Array]::IndexOf($proof.Guest,$moves[0]) -ge $clear -or
        [Array]::IndexOf($proof.Guest,$moves[1]) -le $clear -or
        [Array]::IndexOf($proof.Guest,$moves[1]) -ge [Array]::IndexOf($proof.Guest,$sent[2])) {
        if ($LooseReconnect) { throw 'Invalid loose reconnect evidence.' }
        throw 'Invalid foreign cartridge evidence.'
    }
    if ($applied.Count -ne 1 -or
        $applied[0] -cnotmatch '^\[Gear\] Cartridge applied seq=([0-9]{1,10}) first=([0-9]{1,10}) last=([0-9]{1,10})$' -or
        [Array]::IndexOf($proof.Guest,$applied[0]) -le $clear -or
        [Array]::IndexOf($proof.Guest,$applied[0]) -ge [Array]::IndexOf($proof.Guest,$moves[1])) {
        throw 'Invalid cartridge receipt sequence.'
    }
    $seq = [long]$Matches[1]
    $first = [long]$Matches[2]
    $last = [long]$Matches[3]
    $width = ($last - $first + 4294967296L) % 4294967296L
    if ($first -gt [uint32]::MaxValue -or $last -gt [uint32]::MaxValue -or $seq -gt [uint32]::MaxValue -or
        $width -gt [int]::MaxValue -or (($seq - $first + 4294967296L) % 4294967296L) -gt $width) {
        throw 'Invalid cartridge receipt sequence.'
    }
    if ($RetryCartridge) {
        if ($retries.Count -ne 3 -or
            $retries[0] -cnotmatch '^\[CartridgeRetry\] pending anchor=([0-9]{1,10}) seq=([0-9]{1,10}) token=([1-9][0-9]{0,3})$') {
            throw 'Invalid same-anchor cartridge retry.'
        }
        $anchor = [long]$Matches[1]
        $offered = [long]$Matches[2]
        $token = [int]$Matches[3]
        if ($anchor -gt [uint32]::MaxValue -or $offered -ne $seq -or $token -gt 1024 -or
            $retries[1] -cne "[CartridgeRetry] cleared anchor=$anchor seq=$seq token=$token" -or
            $retries[2] -cne "[CartridgeRetry] PASS resolved seq=$seq token=$token" -or
            [Array]::IndexOf($proof.Guest,$retries[0]) -le [Array]::IndexOf($proof.Guest,$moves[0]) -or
            [Array]::IndexOf($proof.Guest,$retries[0]) -ge $clear -or
            [Array]::IndexOf($proof.Guest,$retries[1]) -le $clear -or
            [Array]::IndexOf($proof.Guest,$retries[1]) -ge [Array]::IndexOf($proof.Guest,$retries[2]) -or
            [Array]::IndexOf($proof.Guest,$retries[2]) -ge [Array]::IndexOf($proof.Guest,$applied[0])) {
            throw 'Invalid same-anchor cartridge retry.'
        }
        Write-Host "PASS same-anchor cartridge retry anchor=$anchor seq=$seq token=$token"
    }
    if ($LooseReconnect) { Write-Host "PASS loose original removed and identical control retained, $identity profile=$sessionId" }
    Write-Host "PASS transferred live cartridge removed once, $identity profile=$sessionId"
}
if ($loose.Count) { Write-Host "PASS disposable M1911 chamber and loose cartridge identity, $identity profile=$sessionId" }
Write-Host "PASS original LLS on host, replacement SLL on guest, $identity profile=$sessionId"
