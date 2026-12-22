# GuestRestart supplies the ordinary trade extraction switches and checks the archive.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$Profile)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = Join-Path $project 'build\lab'
$key = $Profile.ToString('D')
if ($Profile -eq [guid]::Empty -or $env:RETUBED_COOP_TRIAL_REJOIN -cne 'write' -or
    $env:RETUBED_COOP_TRIAL_TRADE -ne '1' -or $env:RETUBED_COOP_TRIAL_TRADE_PARK -ne '1' -or
    $env:RETUBED_COOP_TRIAL_TRADE_EXTRACT -ne '1' -or $env:RETUBED_COOP_TRIAL_COLD_RETURN -ne '1') {
    throw 'Use GuestRestart with a new interrupted trade extraction profile.'
}
$hostPath = Join-Path $lab "PairHost\profiles\$key"
if ((Test-Path -LiteralPath $hostPath) -or (Test-Path -LiteralPath "$lab/PairGuest/profiles/$key")) {
    throw 'Refusing to interrupt an existing campaign.'
}
$root = $env:RETUBED_ROOT
if (!$root) { $root = Split-Path -Parent (Split-Path -Parent $project) }
$root = (Resolve-Path -LiteralPath $root).Path
$exe = (Resolve-Path -LiteralPath "$root/recompdata/game/RETUBED.exe").Path
$proof = (New-Item -ItemType Directory -Path "$lab/interrupt-$key").FullName
$started = Get-Date
$watch = Start-Job -ArgumentList $hostPath,$exe,$proof,$key,$started -ScriptBlock {
    param($hostPath,$exe,$proof,$key,$started)
    $ErrorActionPreference = 'Stop'
    $marker = Join-Path $proof 'committed'
    while (!(Test-Path -LiteralPath $marker -PathType Leaf)) {
        if ((Get-Date) -gt $started.AddMinutes(4)) { throw 'Timed out waiting for the purchase deposit.' }
        Start-Sleep -Milliseconds 100
    }
    if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($marker)) -cne $key) {
        throw 'Wrong trade commit marker.'
    }
    # Exact executable, unique userdata argument and process creation time.
    $argument = '(?:^|\s)-recomp-userdata\s+"?' + [regex]::Escape($hostPath) + '"?(?:\s|$)'
    $hosts = @(Get-CimInstance Win32_Process -Filter "Name='RETUBED.exe'" | Where-Object {
        $_.ExecutablePath -eq $exe -and $_.CreationDate -ge $started -and $_.CommandLine -match $argument -and
        [regex]::Matches($_.CommandLine,'(?i)(?:^|\s)-recomp-userdata\s').Count -eq 1
    })
    if ($hosts.Count -ne 1) { throw 'Could not uniquely identify the new disposable trade host.' }
    $game = Get-Process -Id $hosts[0].ProcessId
    if ($game.Path -ne $exe -or [Math]::Abs(($game.StartTime-$hosts[0].CreationDate).TotalSeconds) -gt 0.01) {
        throw 'Trade host process changed.'
    }
    Stop-Process -InputObject $game -Force
    if (!$game.WaitForExit(10000) -or !$game.HasExited) { throw 'Trade host is still running.' }
    $temporary = Join-Path $proof 'stopped.tmp'
    $stream = [IO.File]::Open($temporary,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try {
        $bytes = [Text.Encoding]::ASCII.GetBytes($key)
        $stream.Write($bytes,0,$bytes.Length)
        $stream.Flush($true)
    } finally { $stream.Dispose() }
    [IO.File]::Move($temporary,(Join-Path $proof 'stopped'))
    'PASS stopped the disposable host after the purchase deposit.'
}
$old = [Environment]::GetEnvironmentVariable('RETUBED_COOP_TRADE_INTERRUPT')
try {
    $env:RETUBED_COOP_TRADE_INTERRUPT = $key
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $Profile -Root $root
    # A failed launch can leave the watcher waiting for a marker that will never exist.
    Wait-Job -Job $watch -Timeout 5 | Out-Null
    Receive-Job -Job $watch -ErrorAction Stop
    if ($watch.State -ne 'Completed') { throw 'Trade host watcher did not complete.' }
} finally {
    if ($null -eq $old) { Remove-Item Env:RETUBED_COOP_TRADE_INTERRUPT -ErrorAction SilentlyContinue }
    else { $env:RETUBED_COOP_TRADE_INTERRUPT = $old }
    Remove-Job -Job $watch -Force -ErrorAction Continue
}
# The expected nonzero child exit has now been checked against the watcher and logs.
exit 0
