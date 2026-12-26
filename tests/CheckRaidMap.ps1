[CmdletBinding()]
param(
    # Each case is "seed:stage*pieces/stage*pieces/stage*pieces", one group for
    # each section. Stages are the campaign's 0-5, and 6 is Infected Reach. One
    # stage alone loads that facility unchanged, for comparison. The variable
    # RAID_PLANS=n only plans n maps and draws them. RAID_SPAN=seconds for each
    # facility measures how long maps get, and how gunshots fade.
    [string[]]$Cases = @('4101:0*3/1*3/3*3'),
    [switch]$BuildOnly,
    [int]$Seconds = 300
)
# Builds joined raid maps in the real game with a disposable save and loader.
$ErrorActionPreference = 'Stop'
$Cases = @($Cases -split ';')
$project = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $project)
$game = "$root\recompdata\game"; $core = "$root\recompdata\mods\BepInEx\core"
if (!$BuildOnly -and (Get-Process RETUBED -ErrorAction SilentlyContinue | Where-Object Path -eq "$game\RETUBED.exe")) { throw 'Close the game first.' }
$lab = "$project\build\lab\raid-$(Get-Date -Format yyyyMMdd-HHmmss)"; $loader = "$lab\BepInEx"
New-Item -ItemType Directory -Force "$loader\core","$loader\plugins","$lab\user\SaveData","$lab\logs" | Out-Null
Copy-Item "$core\*.dll" "$loader\core"
$refs = Get-ChildItem "$game\RETUBED_Data\Managed\*.dll","$core\BepInEx.dll","$core\0Harmony.dll" | ForEach-Object { "-r:$($_.FullName)" }
$env:DOTNET_ROLL_FORWARD = 'Major'
& "$root\app\dotnet\dotnet.exe" "$root\app\tools\roslyn\tasks\net6.0\bincore\csc.dll" -noconfig -nologo -nostdlib+ -target:library -langversion:latest '-nowarn:1701,1702' "-out:$loader\plugins\RaidProbe.dll" $refs "$PSScriptRoot\RaidProbe.cs" "$project\src\Plugin\RaidMap.cs" "$project\src\Plugin\RaidLoad.cs"
if ($LASTEXITCODE) { throw 'Raid probe compilation failed.' }
if ($BuildOnly) { Remove-Item -LiteralPath $lab -Recurse; return 'Built.' }
'{"ints": {"Footlong_SaveProfileIndex": 1}, "strings": {}}' | Set-Content "$lab\user\recomp_prefs.json"
$info = [Diagnostics.ProcessStartInfo]::new("$root\app\python\python.exe"); $info.UseShellExecute = $false
foreach ($value in "$game\launch.py",'--hub','--desktop',$(if (!$env:RAID_SPAN) { '--no-sound' }),'--','--doorstop-enabled','true','--doorstop-target-assembly',
    "$loader\core\BepInEx.Preloader.dll",'-recomp-userdata',"$lab\user",'-screen-fullscreen','0','-screen-width','640','-screen-height','360') { if ($value) { $info.ArgumentList.Add($value) } }
$info.Environment['RAID_PROBE'] = $Cases -join ';'
$info.Environment['RETUBED_LOGS'] = "$lab\logs"; $info.Environment['RECOMPLAUNCHER_DATA'] = $lab
$info.RedirectStandardOutput = $true
$process = [Diagnostics.Process]::Start($info)
$null = $process.StandardOutput.ReadToEndAsync()
if (!$process.WaitForExit($Seconds * 1000)) { $process.Kill($true); $timeout = $true }
$log = Get-ChildItem "$lab\logs" -Filter 'player_*.log' | Select-Object -Last 1
$lines = Get-Content -LiteralPath $log.FullName
$lines -match 'Raid Probe\]' | ForEach-Object { $_ -replace '^\[Info\s*:\s*','[' }
$lines | Select-String '^\[(Error|Warning)\s*:|Exception' | Group-Object Line | Sort-Object Count -Descending | Select-Object -First 12 | ForEach-Object { "$($_.Count)x $($_.Name)" }
"log $($log.FullName)"
$done = @($lines -match 'RAID case ').Count
if ($timeout -or $done -ne $Cases.Count) { throw "Only $done of $($Cases.Count) maps finished." }
"Finished $done maps in $([int]((Get-Date) - $process.StartTime).TotalSeconds)s"
