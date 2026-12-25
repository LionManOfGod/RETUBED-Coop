# Exercise only the archived-log verifier, with no launcher in the disposable tree.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$root = Join-Path $project ("build/range-" + [guid]::NewGuid().ToString('N'))
$trial = [guid]::NewGuid()
$names = 'player_20260101_000001.log','player_20260101_000002.log'
$reset = '[Sandbox] PASS score reset 37 idle=0 running=0 next=11 revisions=3/4/5'
function Write-TrialLogs([string]$Fault) {
    foreach ($role in 'Host','Guest') {
        $guest = $role -eq 'Guest'
        $folder = [IO.Directory]::CreateDirectory("$root/build/lab/Pair$role/logs").FullName
        $events = @(
            "[Recomp] user data folder (-recomp-userdata): $root/build/lab/Pair$role/profiles/$trial"
            if (!$guest) { '[Sandbox] PASS host station button 15' }
            '[Sandbox] Loaded extref://footlong.base/SceneDef_ChallengesRange catalog=123'
            '[Sandbox] Range devices=0'
            foreach ($i in 1,2) {
                if ($guest) { '[Sandbox] Followed host bay=2 slot=1 at=(0,0,0)' }
                '[Sandbox] PASS bay arrival bay=2 offset=0.90'
            }
            '[Sandbox] PASS same bay restart'
            '[Sandbox] Practical courses=0'
            if ($guest) {
                '[Sandbox] Observed target at (0,0,0)'
                '[Sandbox] Guest firing from (1,0,0) at (1,2,3)'
                '[Sandbox] PASS moving bullseye guest fire deltaMm=6 intervalMs=50 ageMs=0'
            } else {
                '[Sandbox] Native bullseye at (1,0,0) radius=0.25'
                '[Sandbox] PASS moving bullseye host completion deltaMm=8 intervalMs=50 ageMs=0'
            }
            '[Sandbox] PASS shared bullseye hit points=100'
            '[Sandbox] PASS running challenge clock and points'
            if (!$guest) { $reset }
            elseif ($Fault -eq 'gap') { $reset.Replace('3/4/5','3/5/6') }
            elseif ($Fault -eq 'stale') { $reset.Replace('3/4/5','3/3/4') }
            elseif ($Fault -eq 'different') { $reset.Replace('3/4/5','5/6/7') }
            elseif ($Fault -eq 'oldscore') { $reset.Replace('running=0','running=37') }
            elseif ($Fault -eq 'duplicate') { $reset; $reset }
            elseif ($Fault -notin 'missing','late') { $reset }
            '[Sandbox] PASS failure, dismissal, standard and practical scores'
            if ($guest -and $Fault -eq 'late') { $reset }
            if ($guest) { '[Sandbox] Followed host bay=0 slot=1 at=(0,0,0)' }
            '[Sandbox] PASS lobby return bay=0 offset=0.90'
            '[Sandbox] Guest owns pistol 45'
            '[Sandbox] PASS guest lifted equipped pistol 45'
            if ($Fault -ne 'old') {
                $release = '[Sandbox] PASS handback release id=45 guest=101 epoch=1/2'
                $grip = '[Sandbox] PASS handback right id=45 host=102 epoch=2 shots=0'
                $drop = '[Sandbox] PASS handback loose id=45 epoch=3 rounds=3 shots=0'
                if ($guest) {
                    if ($Fault -eq 'same') { $grip = $grip.Replace('102','101') }
                    if ($Fault -eq 'owner') { $release = $release.Replace('101','103') }
                    if ($Fault -eq 'epoch') { $drop = $drop.Replace('epoch=3','epoch=4') }
                    if ($Fault -eq 'lease') { $grip = $grip.Replace('epoch=2','epoch=3') }
                    if ($Fault -eq 'item') { $grip = $grip.Replace('id=45','id=46') }
                    if ($Fault -eq 'shot') { $grip = $grip.Replace('shots=0','shots=1') }
                }
                $release
                $grip
                if (!$guest -or $Fault -ne 'held') { $drop }
            }
            if ($guest) { '[Sandbox] Return requested via wrist menu' }
            '[Info   :Multiplayer by LionManOfGod] PASS sandbox return with unchanged account'
        )
        [IO.File]::WriteAllLines((Join-Path $folder $names[[int]$guest]),[string[]]$events)
    }
}
try {
    [void][IO.Directory]::CreateDirectory("$root/tests")
    Copy-Item -LiteralPath "$PSScriptRoot/SmallRange.ps1" -Destination "$root/tests"
    Write-TrialLogs 'old'
    & "$root/tests/SmallRange.ps1" -Moving -ResetScore -ReplayLogs $names 6>$null
    Write-TrialLogs ''
    & "$root/tests/SmallRange.ps1" -Moving -ResetScore -Handback -ReplayLogs $names 6>$null
    foreach ($fault in 'gap','stale','different','oldscore','duplicate','missing','late','wrongmode','same','owner','epoch','lease','item','shot','held','unrequested') {
        Write-TrialLogs $fault
        try {
            & "$root/tests/SmallRange.ps1" -Moving -ResetScore:($fault -ne 'wrongmode') -Handback:($fault -ne 'unrequested') -ReplayLogs $names 6>$null
        } catch {
            if ($_.Exception.Message -notmatch '^(Invalid Guest handback|Guest changed small range|Wrong Guest score reset revisions|Missing or repeated (Host|Guest) small range events|Unexpected Guest small range event)') { throw }
            continue
        }
        throw "Accepted incorrect range proof $fault"
    }
    # Exercise only a stubbed pair under a synthetic install after all replay checks.
    [void][IO.Directory]::CreateDirectory("$root/scripts")
    [IO.File]::WriteAllText("$root/build/RetubedCoop.dll",'fake')
    [IO.File]::WriteAllText("$root/tests/SoloGuard.ps1",@"
function Get-SoloRoots([string]`$InstallRoot) { 'synthetic' }
function Invoke-SoloGuard([string[]]`$Roots,[scriptblock]`$Action) {
    if (`$Roots[0] -ne 'synthetic') { throw 'Missing synthetic save check' }
    `$guarded = 1
    & `$Action
}
"@)
    [IO.File]::WriteAllText("$root/scripts/Start-Hub.ps1",@"
param([switch]`$Pair,[switch]`$Campaign,[guid]`$Session)
if (!`$Pair -or !`$Campaign -or `$Session -eq [guid]::Empty -or `$guarded -ne 1 -or
    `$env:RETUBED_COOP_RANGE -ne 'small' -or `$env:RETUBED_COOP_TRIAL_SANDBOX -ne '1' -or
    `$env:RETUBED_COOP_TRIAL_MOVING_RANGE -ne '1' -or `$env:RETUBED_COOP_TRIAL_SCORE_RESET -ne '1' -or
    `$env:RETUBED_COOP_TRIAL_HANDBACK -ne '1' -or `$env:RETUBED_COOP_TRIAL_REJOIN) {
    throw 'Missing small range isolation'
}
throw 'Synthetic range stop'
"@)
    $saved = @{}
    try {
        foreach ($key in 'RETUBED_ROOT','RETUBED_COOP_TRIAL_REJOIN','RETUBED_COOP_TRIAL_HANDBACK','RETUBED_COOP_RANGE') {
            $saved[$key] = [Environment]::GetEnvironmentVariable($key)
        }
        $env:RETUBED_ROOT = $root
        $env:RETUBED_COOP_TRIAL_REJOIN = 'write'
        $env:RETUBED_COOP_TRIAL_HANDBACK = '0'
        $env:RETUBED_COOP_RANGE = 'large'
        try {
            & "$root/tests/SmallRange.ps1" -Moving -ResetScore -Handback
            throw 'Did not stop at the synthetic launcher'
        } catch { if ($_.Exception.Message -ne 'Synthetic range stop') { throw } }
        if ($env:RETUBED_COOP_TRIAL_REJOIN -ne 'write' -or $env:RETUBED_COOP_TRIAL_HANDBACK -ne '0' -or
            $env:RETUBED_COOP_RANGE -ne 'large') { throw 'Range settings leaked after failure' }
        [IO.File]::Open("$root/build/RetubedCoop.dll",'Open','ReadWrite','None').Dispose()
    } finally {
        foreach ($key in $saved.Keys) {
            if ($null -eq $saved[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$saved[$key]) }
        }
    }
    Write-Host 'PASS small range reset and handback evidence and malformed paired histories'
} finally {
    if ((Split-Path -Parent $root) -eq (Join-Path $project 'build') -and
        (Split-Path -Leaf $root) -match '^range-[0-9a-f]{32}$' -and (Test-Path -LiteralPath $root)) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
