# Synthetic logs and launcher only. No installed game, solo data or native DLL.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$root = Join-Path $project ("build/duo-" + [guid]::NewGuid().ToString('N'))
$key = [guid]::NewGuid()
$result = '[Duo] PASS result id=7 revision=12 shots=4 outside=2 points=-40 penalties=40 total=0'
$idle = '[Duo] PASS idle id=7 revision=13 owner=12 epoch=5'
$lift = '[Sandbox] PASS guest lifted equipped pistol 7'
$done = '[Info   :Multiplayer by LionManOfGod] PASS sandbox return with unchanged account'
$dry = '[Sandbox] PASS shared guest inside and dry fire unchanged'
$retry = '[Duo] PASS guest dismissed ms=960 updates=2'
$server = @(
    "[Recomp] user data folder (-recomp-userdata): $root/PairHost/profiles/$key"
    $lift
    '[Duo] guest inside shots=1 outside=0'
    $dry
    '[Duo] host outside shots=2 outside=1'
    '[Duo] moved shots=2 outside=1'
    '[Duo] guest outside shots=3 outside=2'
    '[Duo] host inside shots=4 outside=2'
    $result
    '[Duo] PASS host kept card ms=2500'
    '[Duo] fresh setup shots=0 outside=0'
    $idle
    $done
)
$client = @(
    "[Recomp] user data folder (-recomp-userdata): $root/PairGuest/profiles/$key"
    $lift
    $result
    $retry
    $idle
    '[Sandbox] Return requested via wrist menu'
    $done
)
function Assert-Duo([string[]]$Authority=$server,[string[]]$Player=$client,[switch]$Invalid) {
    [IO.File]::WriteAllLines("$root/server.log",$Authority)
    [IO.File]::WriteAllLines("$root/client.log",$Player)
    try {
        & "$PSScriptRoot/VerifyRangeDuo.ps1" -Profile $key -HostLog "$root/server.log" -GuestLog "$root/client.log" 6>$null
    } catch {
        if (!$Invalid -or $_.Exception.Message -notlike 'Invalid duo *') { throw }
        return
    }
    if ($Invalid) { throw 'Accepted incorrect interleaved result.' }
}
try {
    foreach ($folder in 'build','scripts','tests') { [void][IO.Directory]::CreateDirectory("$root/$folder") }
    Assert-Duo
    Assert-Duo -Invalid -Authority ($server -replace 'host outside shots=2 outside=1','host outside shots=2 outside=0')
    Assert-Duo -Invalid -Authority ($server -replace 'guest outside shots=3','guest outside shots=4')
    Assert-Duo -Invalid -Authority ($server -ne $dry)
    Assert-Duo -Invalid -Authority ($server -replace 'ms=2500','ms=2499')
    Assert-Duo -Invalid -Authority ($server -replace 'fresh setup shots=0','fresh setup shots=4')
    Assert-Duo -Invalid -Player ($client + $result)
    Assert-Duo -Invalid -Player ($client -replace 'points=-40','points=-39')
    Assert-Duo -Invalid -Player ($client -replace 'revision=13','revision=12')
    Assert-Duo -Invalid -Player ($client -replace 'owner=12','owner=14')
    Assert-Duo -Invalid -Player ($client -replace 'updates=2','updates=1')
    Assert-Duo -Invalid -Player ($client -replace 'ms=960','ms=949')
    Assert-Duo -Invalid -Player ($client -replace 'pistol 7','pistol 8')
    Assert-Duo -Invalid -Player ($client -replace "$key","$([guid]::NewGuid())")
    Assert-Duo -Invalid -Player ($client -ne $done)
    Assert-Duo -Invalid -Player ($client + '[Sandbox] PASS shared guest score shots=2 outside=1')
    Copy-Item -LiteralPath "$PSScriptRoot/CheckRangeDuo.ps1" -Destination "$root/tests"
    [IO.File]::WriteAllText("$root/build/RetubedCoop.dll",'fake')
    [IO.File]::WriteAllText("$root/tests/SoloGuard.ps1",@"
function Get-SoloRoots([string]`$InstallRoot) { 'synthetic' }
function Invoke-SoloGuard([string[]]`$Roots,[scriptblock]`$Action) {
    `$guarded = `$Roots[0]
    & `$Action
}
"@)
    [IO.File]::WriteAllText("$root/scripts/Start-Hub.ps1",@"
param([switch]`$Pair,[switch]`$Campaign,[guid]`$Session)
if (!`$Pair -or !`$Campaign -or `$Session -eq [guid]::Empty -or `$guarded -ne 'synthetic' -or
    `$env:RETUBED_COOP_TRIAL_DUO -cne "`$Session" -or `$env:RETUBED_COOP_TRIAL_REJOIN -or
    `$env:RETUBED_COOP_RANGE -ne 'large' -or `$env:RETUBED_COOP_TRIAL_KIT_REVERSE -ne "`$expectedReverse") {
    throw 'Bad duo isolation'
}
foreach (`$key in 'SANDBOX','KIT','KIT_RESTART','PENALTIES','SHARED_RANGE') {
    if ([Environment]::GetEnvironmentVariable("RETUBED_COOP_TRIAL_`$key") -ne '1') { throw 'Missing required trial setting' }
}
throw 'Synthetic duo stop'
"@)
    $restore = @{}
    try {
        foreach ($name in 'RETUBED_ROOT','RETUBED_COOP_RANGE','RETUBED_COOP_TRIAL_DUO','RETUBED_COOP_TRIAL_REJOIN') {
            $restore[$name] = [Environment]::GetEnvironmentVariable($name)
        }
        $env:RETUBED_ROOT = $root
        $env:RETUBED_COOP_RANGE = 'small'
        $env:RETUBED_COOP_TRIAL_DUO = 'old'
        $env:RETUBED_COOP_TRIAL_REJOIN = 'read'
        foreach ($expectedReverse in 0,1) {
            try {
                & "$root/tests/CheckRangeDuo.ps1" -Reverse:([bool]$expectedReverse)
                throw 'Did not stop in stub'
            } catch { if ($_.Exception.Message -ne 'Synthetic duo stop') { throw } }
            if ($env:RETUBED_COOP_RANGE -ne 'small' -or $env:RETUBED_COOP_TRIAL_DUO -ne 'old' -or
                $env:RETUBED_COOP_TRIAL_REJOIN -ne 'read') { throw 'Leaked duo environment.' }
            [IO.File]::Open("$root/build/RetubedCoop.dll",'Open','ReadWrite','None').Dispose()
        }
    } finally {
        foreach ($name in $restore.Keys) {
            if ($null -eq $restore[$name]) { [Environment]::SetEnvironmentVariable($name,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($name,$restore[$name]) }
        }
    }
    Write-Host 'PASS interleaved range evidence, negative cases and both isolated launch recipes'
} finally {
    if ((Split-Path -Parent $root) -eq (Join-Path $project 'build') -and
        (Split-Path -Leaf $root) -match '^duo-[0-9a-f]{32}$' -and (Test-Path -LiteralPath $root)) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
