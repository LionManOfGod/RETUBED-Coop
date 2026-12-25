# Exercise the real launcher wrapper and verifier in a disposable tree without a game.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'lost-host-evidence-' + [guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$fakeProject = "$fixture/ModDev/Coop"
$keep = @{}
foreach ($key in 'RETUBED_ROOT','RETUBED_COOP_TRIAL_LOST_HOST','RETUBED_COOP_TRIAL_SEED',
    'RETUBED_COOP_TRIAL_REJOIN','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
    $keep[$key] = [Environment]::GetEnvironmentVariable($key)
}
$used = [Collections.Generic.HashSet[guid]]::new()
$steps = [Collections.Generic.List[string]]::new()
function Write-LostHostPair([guid]$Fresh) {
    if ($Fresh -eq [guid]::Empty -or !$used.Add($Fresh)) { throw 'Synthetic session reused.' }
    $steps.Add('launch')
    $owner = [guid]::NewGuid()
    $guest = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/PairGuest/profiles/$Fresh/coop").FullName
    $accounts = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/PairHost/profiles/$Fresh/coop/slot-1/guests").FullName
    $primary = "$accounts/$($owner.ToString('N')).account"
    [IO.File]::WriteAllBytes("$guest/player.id",$owner.ToByteArray())
    [IO.File]::WriteAllBytes("$guest/guest.ticket",[byte[]]::new(230))
    [IO.File]::WriteAllBytes($primary,([byte[]](0x52,0x43,0x43,0x31) + $owner.ToByteArray() + [byte[]]::new(8)))
    $hash = (Get-FileHash -LiteralPath $primary -Algorithm SHA256).Hash
    switch ($fault) {
        'changedAccount' { [IO.File]::AppendAllText($primary,'changed') }
        'newAccount' { [IO.File]::WriteAllText("$primary.new",'pending') }
        'duplicate' { [IO.File]::WriteAllText("$accounts/other.account",'other') }
        'replica' { [IO.File]::Copy($primary,"$guest/other.account") }
        'wrongPlayer' { [IO.File]::WriteAllBytes("$guest/player.id",[guid]::NewGuid().ToByteArray()) }
        'tornTicket' { [IO.File]::WriteAllBytes("$guest/guest.ticket",[byte[]]::new(1)) }
        'newTicket' { [IO.File]::WriteAllText("$guest/guest.ticket.new",'new') }
    }
    foreach ($side in 'Host','Guest') {
        $logs = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/logs").FullName
        $profilePath = [IO.Path]::GetFullPath("$fakeProject/build/lab/Pair$side/profiles/$Fresh")
        $stamp = [datetime]::new(2026,12,22,0,0,0).AddSeconds($used.Count)
        $path = Join-Path $logs ('player_' + $stamp.ToString('yyyyMMdd_HHmmss',[cultureinfo]::InvariantCulture) + '.log')
        $events = @(
            "[Recomp] user data folder (-recomp-userdata): $profilePath"
            '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Hub'
            '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Facility'
            '[Facility] Beginning level generation of extref://footlong.base/FLevel_Bunker1_UpperReach and seed 1662047190. Weather is extref:///'
            '[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=F798EC59'
            if ($side -eq 'Guest') { '[Info   :Multiplayer by LionManOfGod] [Rejoin] Saved guest return ticket.' }
            "[LostHost] Active role=$side stage=0 alive=True downed=False"
            if ($side -eq 'Guest') {
                '[LostHost] Reconnecting ms=3000 alive=True downed=False'
                '[LostHost] Timeout ms=60000 alive=True downed=False'
                '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Hub'
                '[LostHost] PASS guest Hub ticket=True deaths=0 extraction=False rewards=0'
            } else {
                "[LostHost] Account sha256=$hash"
                '[LostHost] Silence started'
                '[LostHost] PASS host silent ms=70000 guests=1 retry=True accepted=False'
            }
        )
        $report = @($path,'exceptions: 0 (0 distinct)','no crash')
        if ($side -eq 'Guest') {
            switch ($fault) {
                'wrongProfile' { $events[0] += 'other' }
                'missing' { continue }
                'exception' { $report[1] = 'exceptions: 1 (1 distinct)' }
                'crash' { $report[2] = 'crash' }
                'summary' { $report[0] += 'stale' }
                'error' { $events += '[Error  :Multiplayer by LionManOfGod] failure' }
                'cleanup' { $events += "Can't add component to object that is being destroyed." }
                'dead' { $events[6] = $events[6].Replace('True','False') }
                'downed' { $events[8] = $events[8].Replace('False','True') }
                'wrongPlayerRole' { $events[6] = $events[6].Replace('Guest','Host') }
                'tooSoon' { $events[7] = $events[7].Replace('3000','2999') }
                'tooLate' { $events[7] = $events[7].Replace('3000','60000') }
                'deadline' { $events[8] = $events[8].Replace('60000','59999') }
                'timeout' { $events[8] = $events[8].Replace('60000','120000') }
                'ticket' { $events[10] = $events[10].Replace('True','False') }
                'death' { $events[10] = $events[10].Replace('deaths=0','deaths=1') }
                'reward' { $events[10] = $events[10].Replace('rewards=0','rewards=1') }
                'extraction' { $events[10] = $events[10].Replace('False','True') }
                'order' { $events[9],$events[8] = $events[8],$events[9] }
                'layout' { $events[4] = $events[4].Replace('F798EC59','F798EC58') }
                'extra' { Copy-Item -LiteralPath "$fakeProject/build/RetubedCoop.dll" -Destination "$logs/player_extra.log" }
            }
            if ($fault -eq 'missing') { continue }
        } else {
            switch ($fault) {
                'noRetry' { $events[8] = $events[8].Replace('retry=True','retry=False') }
                'accepted' { $events[8] = $events[8].Replace('accepted=False','accepted=True') }
                'silenceShort' { $events[8] = $events[8].Replace('70000','69999') }
                'silenceLong' { $events[8] = $events[8].Replace('70000','120000') }
                'peers' { $events[8] = $events[8].Replace('guests=1','guests=0') }
                'wrongWeather' { $events[3] += 'other' }
                'wrongSeed' { $events[4] = $events[4].Replace('2000510018','2000510019') }
            }
        }
        if ($fault -cmatch "^(omit|duplicate)$side(\d+)$") {
            $i = [int]$Matches[2]
            if ($Matches[1] -ceq 'omit') { $events[$i] = 'omitted' } else { $events += $events[$i] }
        }
        Set-Content -LiteralPath $path -Value $events
        Set-Content -LiteralPath "$path.summary.txt" -Value $report
    }
}
function Test-LostHostCase([string]$Fault='') {
    $steps.Clear()
    $errorText = ''
    try { & "$fakeProject/tests/CheckLostHost.ps1" 6>$null }
    catch { $errorText = $_.Exception.Message }
    if (!$Fault -and $errorText) { throw $errorText }
    if ($Fault -and $errorText -notmatch '^Invalid lost host ') { throw "Unexpected verdict for $Fault [$errorText]" }
    if (($steps -join ',') -ne 'guard,launch,finally' -or
        $env:RETUBED_COOP_TRIAL_LOST_HOST -cne 'stale' -or $env:RETUBED_COOP_TRIAL_SEED -cne 'stale' -or
        $env:RETUBED_COOP_TRADE_INTERRUPT -cne 'stale' -or $env:RETUBED_COOP_TRIAL_REJOIN -cne 'stale' -or
        $null -ne $env:RETUBED_COOP_PURCHASE_LAB) { throw 'Synthetic guard or environment cleanup failed.' }
}
try {
    $env:RETUBED_ROOT = $fixture
    $env:RETUBED_COOP_TRIAL_LOST_HOST = 'stale'
    $env:RETUBED_COOP_TRIAL_REJOIN = 'stale'
    $env:RETUBED_COOP_TRIAL_SEED = 'stale'
    $env:RETUBED_COOP_TRADE_INTERRUPT = 'stale'
    [Environment]::SetEnvironmentVariable('RETUBED_COOP_PURCHASE_LAB',[NullString]::Value)
    foreach ($folder in 'tests','build','scripts') { [void][IO.Directory]::CreateDirectory("$fakeProject/$folder") }
    foreach ($file in 'CheckLostHost.ps1','VerifyLostHost.ps1') {
        Copy-Item -LiteralPath "$PSScriptRoot/$file" -Destination "$fakeProject/tests/$file"
    }
    Set-Content -LiteralPath "$fakeProject/build/RetubedCoop.dll" -Value 'dummy'
    @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $fixture) { throw 'Unexpected synthetic guard path.' }
    'isolated'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if ($Roots.Count -ne 1 -or $Roots[0] -cne 'isolated') { throw 'Missing guard.' }
    $steps.Add('guard')
    try { & $Action } finally { $steps.Add('finally') }
    if ($fault -eq 'guard') { throw 'Invalid lost host guard.' }
}
'@ | Set-Content -LiteralPath "$fakeProject/tests/SoloGuard.ps1"
    @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[guid]$Session)
if (!$Pair -or !$Campaign -or $env:RETUBED_COOP_TRIAL_LOST_HOST -cne "$Session" -or
    $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or $env:RETUBED_COOP_TRIAL_REJOIN -or
    $env:RETUBED_COOP_TRADE_INTERRUPT -or $env:RETUBED_COOP_PURCHASE_LAB) { throw 'Unexpected synthetic launch.' }
if ($fault -eq 'launch') { $steps.Add('launch'); throw 'Invalid lost host launch.' }
Write-LostHostPair $Session
'@ | Set-Content -LiteralPath "$fakeProject/scripts/Start-Hub.ps1"
    Test-LostHostCase
    foreach ($problem in 'launch','guard','wrongProfile','missing','extra','exception','crash','summary','error','cleanup',
        'dead','downed','wrongPlayerRole','tooSoon','tooLate','deadline','timeout','ticket','death','reward','extraction',
        'order','layout','noRetry','accepted','silenceShort','silenceLong','peers','wrongWeather','wrongSeed','changedAccount','newAccount',
        'duplicate','replica','wrongPlayer','tornTicket','newTicket') {
        Test-LostHostCase $problem
    }
    foreach ($side in 'Host','Guest') {
        $last = if ($side -eq 'Host') { 8 } else { 10 }
        foreach ($index in 0..$last) {
            Test-LostHostCase "omit$side$index"
            Test-LostHostCase "duplicate$side$index"
        }
    }
    Write-Host 'PASS isolated lost host lifecycle, timing, return ticket and durable account proof.'
} finally {
    foreach ($key in $keep.Keys) {
        if ($null -eq $keep[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$keep[$key]) }
    }
    $target = Get-Item -LiteralPath $fixture
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
