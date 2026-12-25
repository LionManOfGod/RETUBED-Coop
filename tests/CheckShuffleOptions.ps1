[CmdletBinding()]
param(
    # Options turned off by the host and by the guest. See ShuffleSides.plugin.txt.
    [int]$HostOff = 0, [int]$GuestOff = 127,
    # Stop after the first level change, restart both games and resume with this choice.
    [int]$ResumedHostOff = -1,
    [int]$Seed = 313005737
)
# Plays a two-player desktop campaign in which both players chose different
# Facility Shuffle options. Every level must use the host's.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent (Split-Path -Parent $project)
$game = "$root\recompdata\game"; $core = "$root\recompdata\mods\BepInEx\core"
# Each player has a loader folder, shared with other tests.
$plugins = 'PairHost','PairGuest' | ForEach-Object { "$project\build\lab\$_\Shuffle\BepInEx\plugins" }
New-Item -ItemType Directory -Force $plugins | Out-Null
$helper = "$project\build\ShuffleSides.dll"
$refs = Get-ChildItem "$game\RETUBED_Data\Managed\*.dll","$core\BepInEx.dll","$core\0Harmony.dll" | ForEach-Object { "-r:$($_.FullName)" }
$roll = $env:DOTNET_ROLL_FORWARD
$started = Get-Date
try {
    $env:DOTNET_ROLL_FORWARD = 'Major'
    & "$root\app\dotnet\dotnet.exe" "$root\app\tools\roslyn\tasks\net6.0\bincore\csc.dll" -noconfig -nologo -nostdlib+ -target:library '-nowarn:1701,1702' "-out:$helper" $refs "$PSScriptRoot\ShuffleSides.plugin.txt"
    if ($LASTEXITCODE) { throw 'Helper compilation failed.' }
    foreach ($folder in $plugins) { Copy-Item -LiteralPath $helper -Destination $folder -Force }
    $env:DOTNET_ROLL_FORWARD = $roll
    $env:SHUFFLE_SIDES = "$HostOff,$GuestOff,$ResumedHostOff"
    try {
        if ($ResumedHostOff -ge 0) { & "$PSScriptRoot\TravelRestart.ps1" -FacilityShuffle }
        else { & "$PSScriptRoot\FullCampaign.ps1" -FacilityShuffle -AutoGrid -Seed $Seed }
    } catch {
        # Those checks expect a shuffled route.
        if (!($HostOff -band 1) ) { throw }
        "Route check skipped for an unshuffled run: $($_.Exception.Message)"
    }
} finally {
    $env:DOTNET_ROLL_FORWARD = $roll; $env:SHUFFLE_SIDES = $null
    foreach ($folder in $plugins) {
        if (Test-Path -LiteralPath "$folder\ShuffleSides.dll") { Remove-Item -LiteralPath "$folder\ShuffleSides.dll" }
    }
}
$logs = Get-ChildItem "$project\build\lab" -Recurse -Filter 'player_*.log' | Where-Object CreationTime -ge $started | Sort-Object CreationTime
$sides = @{ host = @(); guest = @() }
$stock = @{ host = @{}; guest = @{} }
foreach ($log in $logs) {
    $lines = Get-Content -LiteralPath $log.FullName
    if (!(($lines -match 'SIDES (host|guest) chose')[0] -match 'SIDES (host|guest)')) { continue }
    $side = $Matches[1]
    $sides[$side] += @($lines -match 'SIDES level=' -replace '^.*SIDES ','')
    foreach ($line in $lines) { if ($line -match 'SIDES stock=(\d+) (.*)$') { $stock[$side][$Matches[1]] = $Matches[2] } }
    $bad = @($lines -match '^\[(Error|Fatal)\s*:\s*(Facility Shuffle|Multiplayer by LionManOfGod)')
    "$side $($log.Name): $($bad.Count) mod errors"
    $sides[$side] | Select-Object -Last 6 | ForEach-Object { "  $side $_" }
    if ($bad) { throw $bad[0] }
}
if (!$sides.host.Count -or (Compare-Object $sides.host $sides.guest -SyncWindow 0)) { throw 'Host and guest built different levels.' }
if ($sides.host.Count -lt $(if ($ResumedHostOff -ge 0) { 2 } else { 6 })) { throw "Only $($sides.host.Count) levels." }
foreach ($level in @($stock.host.Keys) | Sort-Object) {
    if (!$stock.guest.ContainsKey($level)) { continue }
    "  stock level $level same=$($stock.host[$level] -ceq $stock.guest[$level]) chips=$(@($stock.host[$level] -split ' / ').Count)"
    if ($stock.host[$level] -cne $stock.guest[$level]) { throw "Machines differ in level ${level}: $($stock.host[$level]) | $($stock.guest[$level])" }
}
$native = @($sides.host -match 'order=012345')
if ([bool]($HostOff -band 1) -ne ($native.Count -eq $sides.host.Count)) { throw 'Wrong map order.' }
if ($ResumedHostOff -lt 0 -and @($sides.host -match " off=$HostOff ").Count -ne $sides.host.Count) { throw "The host's options were not used." }
"PASS $($sides.host.Count) levels used the host's options on both sides"
