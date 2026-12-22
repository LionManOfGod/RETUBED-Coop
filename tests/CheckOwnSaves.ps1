[CmdletBinding()]
param(
    [string]$Root = $env:RETUBED_ROOT,
    # A SaveData\ProfileN folder to copy. Omit it to start from an empty slot.
    [string]$SourceSlot,
    # Start again with the saves left by the previous run.
    [switch]$Again,
    # Run beside a game someone is playing. Low priority, and only this
    # script's own games are closed if memory runs short.
    [switch]$Alongside,
    # Join from the open room list, over the Tailscale path on loopback.
    [switch]$Rooms,
    [ValidateRange(60,300)][int]$Seconds = 170
)
# Starts two desktop games the way the launcher's Play button does, with every
# installed mod. Both use disposable save copies. No session variables are set.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$Root) { $Root = Split-Path -Parent (Split-Path -Parent $project) }
$game = Join-Path $Root 'recompdata\game'
$mods = Join-Path $Root 'recompdata\mods\BepInEx'
if (!$Alongside -and (Get-Process RETUBED -ErrorAction SilentlyContinue | Where-Object Path -eq "$game\RETUBED.exe")) { throw 'Close the game first.' }
$lab = Join-Path $project 'build\lab'
$loader = Join-Path $lab 'OwnLoader\BepInEx'
New-Item -ItemType Directory -Force "$loader\core","$loader\plugins" | Out-Null
Copy-Item "$mods\core\*.dll" "$loader\core" -Force
$names = foreach ($mod in Get-ChildItem "$mods\plugins" -Directory) {
    Copy-Item -LiteralPath $mod.FullName -Destination "$loader\plugins" -Recurse -Force
    $mod.Name
}
$own = Join-Path $loader 'plugins\RETUBED_Co-op'
New-Item -ItemType Directory -Force $own | Out-Null
Copy-Item "$project\build\RetubedCoop.dll","$project\build\Concentus.dll" $own -Force
$started = Get-Date
function Test-Room([double]$Needed) {
    $os = Get-CimInstance Win32_OperatingSystem
    $script:lowest = [Math]::Min($script:lowest, $os.FreePhysicalMemory / 1MB)
    ($os.FreePhysicalMemory / 1MB) -ge $Needed -and ($os.FreeVirtualMemory / 1MB) -ge 1
}
$lowest = [double]::MaxValue
$runs = foreach ($role in 'host','guest') {
    $data = Join-Path $lab "OwnSaves\$role"
    if (!$Again) {
        # Use a new folder each time instead of clearing an earlier result.
        if (Test-Path -LiteralPath $data) { Move-Item -LiteralPath $data "$data-$($started.ToString('yyyyMMdd-HHmmss'))" }
        New-Item -ItemType Directory -Force "$data\SaveData" | Out-Null
        if ($SourceSlot) { Copy-Item -LiteralPath $SourceSlot -Destination "$data\SaveData\Profile1" -Recurse }
        '{"ints": {"Footlong_SaveProfileIndex": 1}, "strings": {}}' | Set-Content "$data\recomp_prefs.json"
    }
    $logs = Join-Path $lab "OwnSaves\logs-$role"
    New-Item -ItemType Directory -Force $logs | Out-Null
    $info = [Diagnostics.ProcessStartInfo]::new((Join-Path $Root 'app\python\python.exe'))
    $info.UseShellExecute = $false
    foreach ($value in "$game\launch.py",'--hub','--desktop','--no-sound','--','--doorstop-enabled','true',
        '--doorstop-target-assembly',"$loader\core\BepInEx.Preloader.dll",'-recomp-userdata',$data,
        '-screen-fullscreen','0','-screen-width','960','-screen-height','540') { $info.ArgumentList.Add($value) }
    foreach ($key in @($info.Environment.Keys)) { if ($key -like 'RETUBED_COOP_*') { [void]$info.Environment.Remove($key) } }
    $info.Environment['RETUBED_COOP_TRIAL_OWNSAVE'] = $role
    if ($Rooms) { $info.Environment['RETUBED_COOP_TRIAL_PRIVATE'] = '1' }
    $info.Environment['RETUBED_COOP_VOICE'] = 'Off'
    $info.Environment['RETUBED_LOGS'] = $logs
    $info.Environment['RECOMPLAUNCHER_DATA'] = Join-Path $lab 'OwnSaves'
    if ($role -eq 'guest') { Start-Sleep -Seconds 10 }
    if ($Alongside -and !(Test-Room 6)) {
        if ($hostGame -and !$hostGame.HasExited) { $hostGame.Kill($true) }
        throw 'Not enough free memory to test beside the open game.'
    }
    # The games inherit this priority from the launcher process.
    $own = [Diagnostics.Process]::GetCurrentProcess()
    $before = $own.PriorityClass
    try {
        if ($Alongside) { $own.PriorityClass = 'BelowNormal' }
        $process = [Diagnostics.Process]::Start($info)
        if ($Alongside) { $process.PriorityClass = 'BelowNormal' }
    } finally { $own.PriorityClass = $before }
    if ($role -eq 'host') { $hostGame = $process }
    @{ Role = $role; Logs = $logs; Process = $process }
}
$deadline = $started.AddSeconds($Seconds)
while ((Get-Date) -lt $deadline -and ($runs | Where-Object { !$_.Process.HasExited })) {
    if ($Alongside -and !(Test-Room 3)) {
        foreach ($run in $runs) { if (!$run.Process.HasExited) { $run.Process.Kill($true) } }
        throw 'Stopped the test games because memory ran short.'
    }
    Start-Sleep -Seconds 2
}
foreach ($run in $runs) {
    $left = [Math]::Max(1, ($deadline - (Get-Date)).TotalMilliseconds)
    if (!$run.Process.WaitForExit([int]$left)) { $run.Process.Kill($true); $run.TimedOut = $true }
}
if ($Alongside) { "lowest free memory {0:n1} GB" -f $lowest }
$failed = @()
foreach ($run in $runs) {
    $log = Get-ChildItem $run.Logs -Filter 'player_*.log' | Where-Object CreationTime -ge $started | Select-Object -Last 1
    if (!$log) { $failed += "$($run.Role): no log"; continue }
    $lines = Get-Content -LiteralPath $log.FullName
    $lines -match '^\[OwnTrial\]|^\[OwnSave\]' | ForEach-Object { "$($run.Role): $_" }
    if ($run.TimedOut) { $failed += "$($run.Role): timed out" }
    $loaded = @($lines -match '^\[Info\s+:\s+BepInEx\] Loading \[').Count
    if ($loaded -lt $names.Count) { $failed += "$($run.Role): only $loaded of $($names.Count) mods loaded" }
    $wanted = @("PASS $($run.Role) save received every reward once","PASS $($run.Role) reconnect repeated nothing")
    if ($run.Role -eq 'guest') { $wanted += 'PASS leaving co-op kept every reward' }
    if ($Rooms -and $run.Role -eq 'guest') { $wanted += 'PASS guest sees an open room' }
    foreach ($text in $wanted) { if (!($lines -match [regex]::Escape($text))) { $failed += "$($run.Role): missing '$text'" } }
    $errors = @($lines -match '^\[(Error|Fatal)\s*:|^\w[\w.]*Exception:')
    if ($errors) { $failed += "$($run.Role): $($errors.Count) errors, first: $($errors[0])" }
    "$($run.Role): $loaded mods, log $($log.FullName)"
}
if ($failed) { throw ($failed -join [Environment]::NewLine) }
"PASS own saves in $([int]((Get-Date)-$started).TotalSeconds)s"
