[CmdletBinding()]
param(
    [string]$Root = $env:RETUBED_ROOT,
    # A SaveData\ProfileN folder to copy. Omit it to start from an empty slot.
    [string]$SourceSlot,
    # The guest needs its own player identity, so never the host's slot.
    [string]$GuestSlot,
    # Start again with the saves left by the previous run.
    [switch]$Again,
    # Run beside a game someone is playing. Low priority, and only this
    # script's own games are closed if memory runs short.
    [switch]$Alongside,
    # Join from the open room list, over the Tailscale path on loopback.
    [switch]$Rooms,
    # Take items out of the Hub inventory and store them by hand, both players.
    [switch]$Inventory,
    # Start a run while the guest's own Hub items lie on the floor and in hand.
    [switch]$Travel,
    [switch]$TubeOverflow,
    # A guest lends loaded guns in the Hub, the host swaps a magazine, and a run starts.
    [switch]$LentGuns,
    # The same, but the guest quits in the Hub with everything still lent.
    [switch]$LentGunsLeave,
    # The guest uses the host's own Hub items, keeps one and carries one into a run.
    [switch]$Real,
    # The same, but the guest quits in the Hub with one in hand.
    [switch]$RealLeave,
    # Buy a box with the hand scanner and tear it open, both players.
    [switch]$Boxes,
    # The guest pulls the box off the shelf and opens the real one.
    [switch]$RealBoxes,
    # The guest hands a real item to an NPC on the host.
    [switch]$RealGive,
    # A host with no guest: start, next level, wipe and return.
    [switch]$Solo,
    # A guest whose game dies on the loading screen. The host carries on alone.
    [switch]$GuestLeaves,
    # A guest who joins while the host is already in the second level.
    [switch]$Late,
    # With -Late: this one saves and leaves at the scoreboard. The other goes on.
    [ValidateSet('','host','guest')][string]$RestLeaves = '',
    # The host uploads blueprints and the guest shares its own.
    [switch]$Blueprints,
    # rescue: shopkeepers the guest still needs are in the raid. runs: they and the squads are in every level.
    # Two enemies in a raid. One gets out alone, or dies. Both meet in the Hub again.
    [ValidateSet('','exit','death','walk','bots','rates','cost','squadcost','takeoverdead','sight','rescue','runs','solo','goals','sounds','trio','triohub','trioraid','againsthost','homes','homeschute','homesgrind','server','servermods','timmys','modes','doors','besthost','besthostfail','takeover','levelhost','levellost','levelthree','outfits','impact')][string]$Raid = '',
    [int]$RaidSeed,
    # Which squad comes first in a raid with bots.
    [ValidateSet('','Timmy','Warden','Breaker','Magpie','Stalker')][string]$Squad = '',
    # Item sharing, a dishonest host, friendly fire and the raid on the facility's screen.
    [switch]$Share,
    [switch]$SharePvE,
    [switch]$Disconnects,
    # One player looks at and then uses the other's stash and vendo.
    [switch]$Stations,
    # Both games meet through Epic's real servers. Changes this Windows user's Epic device identity.
    [switch]$Epic,
    # With -Epic: friend codes and a room only for friends.
    [switch]$Friends,
    # With -Epic: both pull the lever for a raid against strangers and find each other.
    # group: three games. Two friends go to a third player's room and come back to their own.
    # room: the host takes the stranger into a room it already has. With -Solo: nobody comes.
    [ValidateSet('open','room','group')][string]$Match,
    # With -Epic: go to a range with this machine's lever, such as GrinderTerminal_Sandboxes#2 for its third place.
    [ValidatePattern('^GrinderTerminal_(Challenges|Sandboxes)(#\d)?$')][string]$Lever,
    # The guide in the Hub explains how to wake a friend.
    [switch]$Guide,
    # With -Solo: the station falls back to LAN, then picks this PC's Tailscale by itself.
    [switch]$Network,
    # With -Solo -Network: writes down what stands where in the Hub.
    [switch]$Map,
    # Only this mod is installed, with the extra mods inside it turned on (all) or left alone (off).
    [ValidateSet('','all','off')][string]$Extras = '',
    [ValidateRange(60,600)][int]$Seconds = 170
)
# Starts two desktop games the way the launcher's Play button does, with every
# installed mod. Both use disposable save copies. No session variables are set.
$ErrorActionPreference = 'Stop'
if ($SharePvE) { $Share = $true }
$project = Split-Path -Parent $PSScriptRoot
if (!$Root) { $Root = Split-Path -Parent (Split-Path -Parent $project) }
$game = Join-Path $Root 'recompdata\game'
$mods = Join-Path $Root 'recompdata\mods\BepInEx'
if (!$Alongside -and (Get-Process RETUBED -ErrorAction SilentlyContinue | Where-Object Path -eq "$game\RETUBED.exe")) { throw 'Close the game first.' }
$lab = Join-Path $project 'build\lab'
$loader = Join-Path $lab ($Extras ? 'ExtrasLoader\BepInEx' : 'OwnLoader\BepInEx')
if ($Disconnects) {
    if ($Raid -ne 'levelhost' -or $Epic -or $Alongside -or $Extras -or $env:RETUBED_LAB_PLUGINS) {
        throw 'Use -Disconnects with -Raid levelhost in the isolated local pair only.'
    }
    $loader = Join-Path $lab 'DisconnectLoader\BepInEx'
    $markers = (New-Item -ItemType Directory -Path "$lab/disconnect-$([guid]::NewGuid())").FullName
}
New-Item -ItemType Directory -Force "$loader\core","$loader\plugins" | Out-Null
Copy-Item "$mods\core\*.dll" "$loader\core" -Force
$names = foreach ($mod in Get-ChildItem "$mods\plugins" -Directory | Where-Object { !$Extras -or $_.Name -eq 'LionManOfGod-LionMan_Coop' }) {
    Copy-Item -LiteralPath $mod.FullName -Destination "$loader\plugins" -Recurse -Force
    $mod.Name
}
# Newer versions of other mods than the installed ones, to see that they still fit.
if ($env:RETUBED_LAB_PLUGINS) { Copy-Item "$env:RETUBED_LAB_PLUGINS\*" "$loader\plugins" -Recurse -Force }
$own = Join-Path $loader 'plugins\LionManOfGod-LionMan_Coop'
New-Item -ItemType Directory -Force $own | Out-Null
Copy-Item "$project\build\RetubedCoop.dll","$project\build\Concentus.dll","$project\build\Voices" $own -Recurse -Force
if ($Disconnects) {
    $refs = Get-ChildItem "$game/RETUBED_Data/Managed/*.dll","$mods/core/BepInEx.dll","$mods/core/0Harmony.dll","$own/RetubedCoop.dll" |
        ForEach-Object { "-r:$($_.FullName)" }
    & "$Root/app/dotnet/dotnet.exe" "$Root/app/tools/roslyn/tasks/net6.0/bincore/csc.dll" -nologo -target:library -nostdlib "-out:$loader/plugins/DisconnectTest.dll" @refs "$project/scripts/DisconnectTest.cs"
    if ($LASTEXITCODE) { throw 'Could not compile the disconnect trial.' }
}
if ($Epic) { Copy-Item "$project\build\EOSSDK-Win64-Shipping.dll" $own -Force }
if ($Extras) {
    New-Item -ItemType Directory -Force "$loader\config" | Out-Null
    $on = ($Extras -eq 'all').ToString().ToLower()
    @('[Extra mods]') + @('Facility Shuffle','Sprint Bob','Hit feedback and regen','Quiet Facility','Plain dispenser ammo' | ForEach-Object { "$_ = $on" }) |
        Set-Content "$loader\config\lionmanofgod.coop.cfg"
}
$started = Get-Date
function Test-Room([double]$Needed, [double]$Committed = 1) {
    $os = Get-CimInstance Win32_OperatingSystem
    $script:lowest = [Math]::Min($script:lowest, [Math]::Min($os.FreePhysicalMemory, $os.FreeVirtualMemory) / 1MB)
    ($os.FreePhysicalMemory / 1MB) -ge $Needed -and ($os.FreeVirtualMemory / 1MB) -ge $Committed
}
$lowest = [double]::MaxValue
$alone = $Solo -or $GuestLeaves -or $Late
$roles = if ($Solo) { ,'solo' } elseif ($GuestLeaves) { 'leaver-host','leaver-guest' } elseif ($Late) { 'late-host','late-guest' } elseif ($Match -eq 'group' -or $Raid -match '^(trio|against|server|levelthree)') { 'host','guest','third-guest' } else { 'host','guest' }
$meet = Join-Path $lab "OwnSaves\meet-$($started.ToString('yyyyMMdd-HHmmss'))"
if ($env:RETUBED_LAB_ART -or $Raid -match '^(trio|against|homes|server|modes|best|takeover|level|outfits|impact|doors)') { New-Item -ItemType Directory -Force $meet | Out-Null }
$runs = foreach ($role in $roles) {
    $data = Join-Path $lab "OwnSaves\$role"
    if (!$Again) {
        # Use a new folder each time instead of clearing an earlier result.
        if (Test-Path -LiteralPath $data) { Move-Item -LiteralPath $data "$data-$($started.ToString('yyyyMMdd-HHmmss'))" }
        New-Item -ItemType Directory -Force "$data\SaveData" | Out-Null
        $slot = if ($role -like '*guest' -and $GuestSlot) { $GuestSlot } else { $SourceSlot }
        if ($slot) { Copy-Item -LiteralPath $slot -Destination "$data\SaveData\Profile1" -Recurse }
        '{"ints": {"Footlong_SaveProfileIndex": 1}, "strings": {}}' | Set-Content "$data\recomp_prefs.json"
    }
    # Mods that only one of them has.
    $odd = $env:RETUBED_LAB_ODD_ROLE ? $env:RETUBED_LAB_ODD_ROLE : 'guest'
    if ($env:RETUBED_LAB_GUEST_PLUGINS -and $role -eq $odd) {
        $guestLoader = Join-Path $lab 'GuestLoader\BepInEx'
        if (Test-Path -LiteralPath $guestLoader) { Remove-Item -LiteralPath $guestLoader -Recurse -Force }
        New-Item -ItemType Directory -Force (Split-Path $guestLoader) | Out-Null
        Copy-Item -LiteralPath $loader -Destination $guestLoader -Recurse
        Copy-Item "$env:RETUBED_LAB_GUEST_PLUGINS\*" "$guestLoader\plugins" -Recurse -Force
    }
    $logs = Join-Path $lab "OwnSaves\logs-$role"
    New-Item -ItemType Directory -Force $logs | Out-Null
    $info = [Diagnostics.ProcessStartInfo]::new((Join-Path $Root 'app\python\python.exe'))
    $info.UseShellExecute = $false
    # Another copy of the game for the guest, as on another PC.
    $theirs = $role -like '*guest' -and $env:RETUBED_LAB_GUEST_GAME ? $env:RETUBED_LAB_GUEST_GAME : $game
    foreach ($value in "$theirs\launch.py",$(if ($Raid -notlike 'server*' -or $role -ne 'host') { '--hub' }),'--desktop',$(if ($Raid -notin 'sounds','trio') { '--no-sound' }),'--','--doorstop-enabled','true',
        '--doorstop-target-assembly',"$($role -eq $odd -and $guestLoader ? $guestLoader : $loader)\core\BepInEx.Preloader.dll",'-recomp-userdata',$data,
        '-screen-fullscreen','0','-screen-width','960','-screen-height','540',$(if ($env:RETUBED_BULLETS) { '-porttest-ballistics' })) { if ($value) { $info.ArgumentList.Add($value) } }
    foreach ($key in @($info.Environment.Keys)) { if ($key -like 'RETUBED_COOP_*') { [void]$info.Environment.Remove($key) } }
    if ($env:RETUBED_COOP_TRIAL_INPLACE -eq 'fallback') { $info.Environment['RETUBED_COOP_TRIAL_INPLACE'] = $env:RETUBED_COOP_TRIAL_INPLACE }
    if ($env:RETUBED_COOP_TRIAL_HITCH) { $info.Environment['RETUBED_COOP_TRIAL_HITCH'] = $env:RETUBED_COOP_TRIAL_HITCH }
    if ($env:RETUBED_COOP_TRIAL_CENSUS) { $info.Environment['RETUBED_COOP_TRIAL_CENSUS'] = $env:RETUBED_COOP_TRIAL_CENSUS }
    if ($Disconnects) { $info.Environment['RETUBED_COOP_AUTO_DIR'] = $markers }
    $info.Environment['RETUBED_COOP_TRIAL_OWNSAVE'] = $role
    if ($RestLeaves) { $info.Environment['RETUBED_COOP_TRIAL_RESTLEAVE'] = $RestLeaves }
    if ($Squad) { $info.Environment['RETUBED_COOP_TRIAL_BOTS'] = $Squad }
    if ($env:RETUBED_COOP_TRIAL_DOORLOOK) { $info.Environment['RETUBED_COOP_TRIAL_DOORLOOK'] = '1' }
    if ($Inventory) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = '1' }
    if ($TubeOverflow -and $Raid -eq 'runs') { $info.Environment['RETUBED_COOP_TRIAL_OVERFLOW'] = '1' }
    if ($Travel) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'travel' }
    if ($LentGuns) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'guns' }
    if ($LentGunsLeave) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'gunsleave' }
    if ($Real) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'real' }
    if ($RealLeave) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'realleave' }
    if ($RealGive) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'realgive' }
    if ($RealBoxes) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'realshop'; $Boxes = $true }
    elseif ($Boxes) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'shop' }
    if ($Blueprints) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'blueprints' }
    if ($env:RETUBED_COOP_TRIAL_QUIET) { $info.Environment['RETUBED_COOP_TRIAL_QUIET'] = $env:RETUBED_COOP_TRIAL_QUIET }
    if ($env:RETUBED_LAB_ART -or $Raid -match '^(trio|against|homes|server|modes|best|takeover|level|outfits|impact|doors)') { $info.Environment['RETUBED_COOP_TRIAL_MEET'] = $meet; if ($env:TRIO_NET) { $info.Environment['RETUBED_COOP_TRIAL_NET'] = $env:TRIO_NET } }
    if ($Raid) { $info.Environment['RETUBED_COOP_TRIAL_RAID'] = $Raid; if ($RaidSeed) { $info.Environment['RETUBED_COOP_TRIAL_RAID_SEED'] = "$RaidSeed" } }
    if ($Raid -in 'runs','solo','goals','timmys') { $info.Environment['RETUBED_COOP_TRIAL_SQUADS'] = '1' }
    foreach ($key in 'RETICLES','LIE','TWELVE') { if ([Environment]::GetEnvironmentVariable("RETUBED_COOP_TRIAL_$key")) { $info.Environment["RETUBED_COOP_TRIAL_$key"] = [Environment]::GetEnvironmentVariable("RETUBED_COOP_TRIAL_$key") } }
    if ($Lever) { $info.Environment['RETUBED_COOP_TRIAL_LEVER'] = $Lever }
    if ($Match) { $info.Environment['RETUBED_COOP_TRIAL_MATCH'] = $Match }
    if ($Friends) { $info.Environment['RETUBED_COOP_TRIAL_FRIENDS'] = '1' }
    if ($Epic) { $info.Environment['RETUBED_COOP_TRIAL_EPIC'] = $role }
    if ($Stations) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'stations' }
    if ($SharePvE) { $info.Environment['RETUBED_COOP_TRIAL_SHARE_PVE'] = '1' }
    if ($Share) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'share' }
    if ($Guide) { $info.Environment['RETUBED_COOP_TRIAL_INVENTORY'] = 'guide' }
    if ($Map) { $info.Environment['RETUBED_COOP_TRIAL_MAP'] = '1' }
    if ($Network) { $info.Environment['RETUBED_COOP_TRIAL_NETWORK'] = '1' }
    if ($Rooms) { $info.Environment['RETUBED_COOP_TRIAL_PRIVATE'] = '1' }
    $info.Environment['RETUBED_COOP_VOICE'] = 'Off'
    $info.Environment['RETUBED_LOGS'] = $logs
    $info.Environment['RECOMPLAUNCHER_DATA'] = Join-Path $lab 'OwnSaves'
    if ($role -like '*guest') { Start-Sleep -Seconds 10 }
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
    if ($role -notlike '*guest') { $hostGame = $process }
    @{ Role = $role; Logs = $logs; Process = $process }
}
$deadline = $started.AddSeconds($Seconds)
while ((Get-Date) -lt $deadline -and ($runs | Where-Object { !$_.Process.HasExited })) {
    if (($Alongside -and !(Test-Room 3)) -or ($roles.Count -gt 2 -and !(Test-Room .5 .5))) {
        foreach ($run in $runs) { if (!$run.Process.HasExited) { $run.Process.Kill($true) } }
        throw "Stopped the test games because memory ran short, $lowest GB."
    }
    Start-Sleep -Seconds 2
}
foreach ($run in $runs) {
    $left = [Math]::Max(1, ($deadline - (Get-Date)).TotalMilliseconds)
    if (!$run.Process.WaitForExit([int]$left)) { $run.Process.Kill($true); $run.TimedOut = $true }
}
if ($Alongside -or $roles.Count -gt 2) { "lowest free memory {0:n1} GB" -f $lowest }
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
    if ($alone) { $wanted = @("PASS $($run.Role) started a level alone","PASS $($run.Role) reached the next level alone","PASS $($run.Role) returned to an open room alone") }
    if ($run.Role -eq 'leaver-host') { $wanted += 'PASS leaver-host started again alone','Continuing without a guest who stopped responding' }
    if ($run.Role -eq 'late-host') { $wanted = @('PASS late-host let a new player into level 2','PASS late-host sees 1 players and 1 scoreboards','PASS late-host walked','PASS late-host went on with the new player') }
    if ($run.Role -eq 'late-guest') { $wanted = @('PASS late-guest is in the running level with its own gear','PASS late-guest went on to the next level') }
    if ($run.Role -eq 'leaver-guest') { $wanted = @('PASS leaver-guest quit while loading') }
    if ($run.Role -eq 'guest') { $wanted += 'PASS leaving co-op kept every reward','PASS guest was asked: Large reward from the host: $50,000','PASS guest kept its money after a false charge and a refused reward','PASS guest accepted the held reward','Refused a charge of 3' }
    if ($Inventory -or $Boxes -or $Travel -or $LentGuns -or $LentGunsLeave -or $Real -or $RealLeave -or $RealGive) {
        $wanted = @("PASS $($run.Role) save received every reward once","PASS $($run.Role) took an item out and put it back by hand","PASS $($run.Role) finished with stored=")
        $wanted += if ($run.Role -eq 'guest') { 'PASS guest stored a shared item by letting go over the inventory','PASS guest put an item down and stored it again, one copy','PASS guest item moved to the host','PASS guest got an unused item back' } else { 'PASS host item moved to the guest',"PASS host kept the guest's item" }
        if ($Boxes) { $wanted = @("PASS $($run.Role) bought a box that stayed closed, with its zipper","PASS $($run.Role) pulled the zipper and $(if ($RealBoxes) { 'holds' } else { 'let out' }) the","PASS $($run.Role) finished with stored=") }
        if ($RealBoxes -and $run.Role -eq 'guest') { $wanted += 'PASS guest pulled an unpaid box off the shelf from a distance' }
        if ($RealGive) { $wanted = @("PASS $($run.Role) finished with stored=") + $(if ($run.Role -eq 'guest') { 'PASS guest kept the knife nobody asked for','PASS guest gave the real knife to the NPC',"PASS guest paid the host's real coin into their own account" } else { "PASS host's NPC took the guest's knife once and counted it",'PASS host gave up the coin once' }) }
        if ($Travel) { $wanted = @("PASS $($run.Role) finished with stored=") + $(if ($run.Role -eq 'guest') { 'PASS guest kept the item on the floor and carried the other into the run' } else { "PASS host stored none of the guest's items" }) }
        if ($LentGuns) { $wanted = @("PASS $($run.Role) finished with stored=") + $(if ($run.Role -eq 'guest') { 'PASS guest sees both pistols loaded with 3 rounds','PASS guest kept the untouched pistol' } else { 'PASS host sent the changed pistol and its first magazine home, one of each' }) }
        if ($LentGunsLeave) { $wanted = @("PASS $($run.Role) finished with stored=") + $(if ($run.Role -eq 'host') { "PASS host kept its own magazine and none of the guest's items" } else { 'PASS guest left co-op and has all three items again' }) }
        if ($Real -or $RealLeave) {
            $wanted = @("PASS $($run.Role) finished with stored=") + $(if ($run.Role -eq 'host') { 'PASS host has one pistol and one magazine again' } else { 'PASS guest used the real pistol, gave it back in parts and then kept it' })
            $wanted += if ($Real) { if ($run.Role -eq 'host') { 'PASS host kept the magazine and let the knife go' } else { "PASS guest carried the host's knife into the run" } }
                else { if ($run.Role -eq 'host') { 'PASS host has its knife back after the guest left' } else { "PASS guest left the host's knife behind" } }
        }
        # The save on disk has to agree with what the player saw.
        $said = [regex]::Match(($lines -join "`n"), 'finished with stored=(\d+)').Groups[1].Value
        $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead((Join-Path $lab "OwnSaves\$($run.Role)\SaveData\Profile1\footlong.base\Inventory.json.gz")),[IO.Compression.CompressionMode]::Decompress)
        $reader = [IO.StreamReader]::new($zip)
        try { $data = ($reader.ReadToEnd() | ConvertFrom-Json -Depth 100).Data } finally { $reader.Dispose() }
        $count = ($data.InventoryPages | ForEach-Object { @($_.items).Count } | Measure-Object -Sum).Sum + @($data.DumpQueue).Count
        "$($run.Role): $count items in the save file"
        if ("$count" -ne $said) { $failed += "$($run.Role): save file has $count items, game had '$said'" }
    }
    if ($RestLeaves) { $wanted = if ($run.Role -like "*$RestLeaves") { "PASS $($run.Role) left alone" } else { "PASS $($run.Role) went on alone" } }
    if ($Network) { $wanted = 'PASS solo falls back to LAN','PASS solo types a name','PASS solo makes a friend code','PASS solo hosts on Tailscale by default' }
    if ($Raid) {
        $wanted = if ($Disconnects) { 'sustained fire and second level' }
        elseif ($Raid -eq 'rates') { if ($run.Role -eq 'host') { 'measured the guns' } }
        elseif ($Raid -in 'cost','squadcost') { if ($run.Role -eq 'host') { 'measured the frames' } }
        elseif ($Raid -eq 'rescue') { 'locked up in the raid','in the own save after the raid' }
        elseif ($Raid -eq 'runs' -and $TubeOverflow) { if ($run.Role -eq 'guest') { 'one automatic tube item in reserve' } else { 'one fresh squad answered', 'no guest tube item' } }
        elseif ($Raid -eq 'runs') { 'went through all levels with everybody rescued' }
        elseif ($Raid -eq 'sounds') { 'heard loud guns across the largest map and small ones not','heard the voice through the game','knows what the speakers play'; $(if ($run.Role -eq 'host') { 'let enemies near the guest be heard','enemies near the guest fall over' } else { 'walked far from the host' }) }
        elseif ($Raid -eq 'trio') {
            if ($run.Role -eq 'host') { 'counted','knows which guest punched','knows which guest threw the grenade','has the gun once at the end' }
            elseif ($run.Role -eq 'guest') { 'sees the other guest move evenly','muted only the other guest','saw its own hits on an enemy at once','handed the gun to the other guest','was shot with the gun it gave away','was not hurt with friendly fire off','was punched by the other guest','was woken by the other guest','blew the other guest up','leaves with the gun in hand' }
            else { 'sees the other guest move evenly','muted only the other guest','was shot while running','took the other guest''s gun','woke the other guest','was blown up by the other guest''s grenade','took the gun of the one who left' }
        }
        elseif ($Raid -eq 'trioraid') { 'entered the raid with','meets both others in the Hub again'; if ($run.Role -eq 'host') { 'nobody their own squad','sees the friend get out' } }
        elseif ($Raid -eq 'againsthost') { 'entered the raid with','meets both others in the Hub again'; if ($run.Role -eq 'host') { 'keeps its own resources while','lets no enemy wake a guest','resource packs to','keeps the raid going for the two guests' } }
        elseif ($Raid -eq 'modes') { 'sees what the other one broke','plays the match that the guest asked for','is back in the Hub after the matches'; if ($run.Role -eq 'host') { 'counts what the guest shot','respawned with a gun','the guest won the match','lost survival once both' } else { 'got the next gun','respawned with a gun','won the match for everybody','follows the host''s rounds','lost survival with the host' } }
        elseif ($Raid -eq 'servermods') { if ($run.Role -eq 'host') { 'opened a room by itself','left the empty level','stopped and stays closed' } else { 'hears of the server''s mods','may not stay without','left the server''s level' } }
        elseif ($Raid -eq 'server') { if ($run.Role -eq 'host') { 'opened a room by itself','starts by itself','runs level 1 without a player','came back to the Hub after','came back from the range','came back from the raid','left the empty level','opened a new room after','stopped and stays closed' } else { 'sees only the other player','hears of the server''s mods','may not stay without','plays the level that the lever','went on from the scoreboard','is back in the Hub after','went to a range and back','is in a raid as squad','left the server''s level' } }
        elseif ($Raid -eq 'homes') { 'respawned at'; if ($run.Role -eq 'host') { 'plays on after the guest left the level','closed the room in the middle of a level','hosted a room from the wrist menu','saw the same on the wrist' } else { 'left the room in the Hub','joined the room from','left in the middle of a level','joined the running level','after the host left' } }
        elseif ($Raid -eq 'homesgrind') { 'was ground on the way to level 1','kept everything on the way to level 2','kept everything on the way to the Hub','was ground on the way to the raid','kept everything on the way to the Hub after the raid'; if ($run.Role -eq 'host') { 'in the backpack','in a pocket','still holds the knife' } else { 'got a magazine' } }
        elseif ($Raid -eq 'homeschute') { if ($run.Role -eq 'host') { 'sees the basket open with both','was paid','keeps its machine to itself' } else { 'and it stayed in','recycled both for','recycled at the host''s machine','may only look when' } }
        elseif ($Raid -eq 'triohub') { if ($run.Role -eq 'host') { 'gave one item to one of two guests','sold one upgrade to two guests' } else { 'took an item out of the other guest''s stash','has its own things back','at level' } }
        elseif ($Raid -eq 'timmys') { if ($run.Role -eq 'host') { 'fire and reload','pick up his gun again','with the rounds that were left' } else { 'sees all four guns' } }
        elseif ($Raid -eq 'goals') { if ($run.Role -eq 'host') { 'saw every squad do what it is after' } }
        elseif ($Raid -eq 'solo') { if ($run.Role -eq 'host') { 'was hurt by them','played a level without a room' } else { 'left' } }
        elseif ($Raid -eq 'sight') { if ($run.Role -eq 'host') { 'measured what the enemies see' } }
        elseif ($Raid -eq 'outfits') { if ($run.Role -eq 'host') { 'plays several voices at once','opened the room although a seller was dead','on the floor, headset','sees the guest in the same outfit','which fits in no pocket' } else { 'knows the host''s outfit by the same ID','sees the shirt on the floor with its pictures','the shirt moved','picked it up, wears it' } }
        elseif ($Raid -in 'levelhost','levellost','levelthree') { if ($run.Role -eq 'third-guest') { 'stayed down through the host switch and revived with 1 HP','is in the new host''s Hub' } elseif ($run.Role -eq 'host') { 'is in level 2, headset','left the level and is in the Hub' } else { 'runs level 2 after','goes on to level 3 with','is in the Hub with an open room and leads it' } }
        elseif ($Raid -eq 'takeoverdead') { if ($run.Role -eq 'host') { 'is dead for 35 s and the raid stays','sees the last scoreboard after the guest got out' } else { 'plays on beside the dead host','got out and sees the last scoreboard' } }
        elseif ($Raid -eq 'takeover') { if ($run.Role -eq 'host') { 'is in the raid, headset','for the other one and went','opened the Hub for the others and leads it','meets the guest in the Hub' } else { 'runs the raid after','is in the Hub with the host again' } }
        elseif ($Raid -eq 'besthostfail') { 'after a move that failed','is in the level anyway','kept local kit' }
        elseif ($Raid -eq 'besthost') { if ($run.Role -eq 'host') { 'started a level on the other PC','has the room on the own PC again','kept local kit' } else { 'kept local kit','runs the level that the leader started','goes by the leader''s settings','has the own settings back' } }
        elseif ($Raid -eq 'impact') { if ($run.Role -eq 'host') { 'squads go to gunshots','squads run to the alarm','is unknown to the Stalker','stays known to the Stalker','is lost to the Stalker','is given away to the Berserker','saw the Sniper leave','saw the guest fly','woke the guest','was woken by the guest','was slammed' } else { 'keeps the Sniper''s gun','sees the own body where','sees the host''s body in the same place','woke the host','come out of the abyss' } }
        elseif ($Raid -eq 'doors') { if ($run.Role -eq 'host') { 'sees through the glass','triangle out of the glass','metal stayed whole','each frame fell independently at 80000 J','left and right runs','glass follows gunfire from both sides','glass follows physical strikes from both sides','glass blocked sustained contact','reinforced glass ignored taps','shot the sleeping door','pieces asleep','opens doors over broken pieces','it pushed back shut','lost the button','cannot pull a locked door open alone','the alarm called the bosses','ran through a door','cleared the same doorway','saw the guest run through' } else { 'came late and caught up','caught up with one fallen leaf','saw both one-sided runs','misses the same','the host holds ajar','saw it push back shut','hears the alarm','ran through a door' } }
        elseif ($Raid -eq 'walk') { if ($run.Role -eq 'host') { 'entered the raid as squad','walk away from its start' } else { 'entered the raid as squad' } }
        elseif ($Raid -eq 'bots') { if ($run.Role -eq 'guest') { 'entered the raid as squad','bots in their shirts','sees them shoot' } elseif ($Squad -eq 'Stalker') { 'entered the raid as squad','with guns in their hands','ambushed from behind','saw the Stalker flee' } else { 'entered the raid as squad','with guns in their hands','was shot at','found a real' } }
        elseif ($run.Role -eq 'guest') { 'entered the raid as squad','sees who hurt their squad in red','meets the host in the reopened room' } else { 'entered the raid as squad','gets standard rounds for a small derringer only','heals slowly','and stays','is back in the Hub with the other player' }
        if ($Raid -eq 'levelhost') { $wanted = @($wanted) + 'verified the same friend at the scoreboard, countdown and level two' }
        $lines -match '^\[(Raid|Bots|Trio|Goal)\]' | ForEach-Object { "$($run.Role): $_" }
    }
    if ($Blueprints) { $wanted = 'opened the upload screen','has both uploaded blueprints','saw the share button','has every blueprint once' | ForEach-Object { "PASS $($run.Role) $_" } }
    if ($Guide) {
        $wanted = 'sees the guide in his shirt','heard about God','saw him go down under six stars','heard him when he was shot','heard him when he was cut','saw him get up again','saw him run, jump over the railing, hide and come back','can approve and hide outfits' | ForEach-Object { "PASS $($run.Role) $_" }
        $wanted += if ($run.Role -eq 'guest') { 'PASS guest waved and got the choices','PASS guest wears the shirt, also after loading the save' } else { 'PASS host saw him without his shirt','PASS host sees the guest in the shirt','PASS host sees the guest''s own clothes' }
    }
    if ($Match) {
        $wanted = if ($Solo) { 'was refused with an unknown mod','plays against bots because nobody came','pulled the lever for a raid against bots','is in a raid against bots' } else { 'pulled the lever and looks for players','is in the raid as squad','is alone in the Hub again' }
        if ($Match -eq 'group') { $wanted = if ($run.Role -eq 'third-guest') { 'pulled the lever and looks for players','is in the raid as squad 1 with 0 friends','is alone in the Hub again' } else { 'went to the other room together','is in the raid as squad 2 with 1 friends','is with the friend in their own room again' } }
        $wanted = $wanted | ForEach-Object { "PASS $($run.Role) $_" }
    }
    elseif ($Friends) {
        $wanted = if ($run.Role -eq 'host') { 'turned away somebody','keeps the friend, Trial Guest' } else { 'had to leave: Only friends','may stay' }
        $wanted = $wanted | ForEach-Object { "PASS $($run.Role) $_" }
    }
    elseif ($Epic -and $Raid) { $wanted = @($wanted) + $(if ($run.Role -eq 'host') { 'PASS host opened a public room on Epic' } else { "PASS $($run.Role) reads the description over Epic","PASS $($run.Role) joined over Epic" }) }
    elseif ($Epic -and !$Travel -and !$Late) {
        $wanted = if ($run.Role -eq 'guest') { 'guest joined with the code','guest left','guest sees the room with 1 of 4, In the Hub','guest joined from the list','guest was removed: The host removed you' }
            else { 'host opened a private room on Epic','host met the guest who had the code','host opened a public room','host removed the stranger','host stays alone in the room' }
        if ($Lever) { $wanted = ,"$($run.Role) is at the range with the other player" }
        $wanted = $wanted | ForEach-Object { "PASS $_" }
    }
    if ($Share) {
        $wanted = if ($run.Role -eq 'guest') { 'kept what it put down','got a stolen item back','kept the item in its hand','sees the host''s friendly fire setting','kept its gear on','shared what it put down in the raid','put a found pistol back for everybody' }
            else { 'saw nothing the guest keeps','hurts nobody with friendly fire off','hurts a friend with it on','started a raid from the facility screen','has the found pistol in the room again' }
        $wanted = $wanted | ForEach-Object { "PASS $($run.Role) $_" }
        if ($run.Role -eq 'host') { $wanted += 'PASS raid Continue and Scavenger selection.', 'PASS a late shot at a running enemy' }
        else { $wanted += 'PASS guest Scavenger on panel wake.' }
        if ($SharePvE) {
            $wanted += "PASS $($run.Role) PvE in squad 1 with Scavenger."
            if ($run.Role -eq 'host') { $wanted += 'PASS raid Back cleared selection and PvE kept bots on.' }
        }
    }
    if ($Stations) {
        $wanted = if ($run.Role -eq 'guest') { 'may only look until the host allows more','took an item out of the host''s stash','put it back','lost what the host took back','stash gave up what the host took back','bought an upgrade for the host','spawned an item at the host''s vendo','saw friendly fire count down and go off','finished with stored=' }
            else { 'took an item back','has everything back and paid for the rest','finished with stored=' }
        $wanted = $wanted | ForEach-Object { "PASS $($run.Role) $_" }
    }
    if ($Rooms -and $run.Role -eq 'guest') { $wanted += 'PASS guest sees an open room' }
    foreach ($text in $wanted) { if (!($lines -match [regex]::Escape($text))) { $failed += "$($run.Role): missing '$text'" } }
    $native = 0
    $errors = @(for ($n = 0; $n -lt $lines.Count; $n++) {
        if ($lines[$n] -notmatch '^\[(Error|Fatal)\s*:|^\w[\w.]*Exception:') { continue }
        # Two base-game errors on leaving a scene: the stash screen was still
        # filling (it does not save a partial page), and a stack breaking up.
        $stack = $lines[($n + 1)..[Math]::Min($n + 5,$lines.Count - 1)] -join "`n"
        if ($alone -and ($stack -match 'Footlong\.GridStorage\.RestoreStateAsync' -or
            $stack -match 'Footlong\.Throwable\.Throw .*\n.*MultiGrabInstance\.Dissolve')) { $native++; continue }
        # The game lists an enemy that it does not have.
        if ($stack -match 'Parameter name: profile' -and $stack -match 'Footlong\.SosigSpawner\.SpawnAsync') { $native++; continue }
        # Who leaves a level at once is still in its first room, which waits for them to walk out.
        if ($Raid -in 'homes','homesgrind','server','servermods','modes','besthost','besthostfail','takeover','takeoverdead','levelhost','levellost','levelthree','trioraid' -and $stack -match 'Footlong\.FacilitySpawnRoom\.WaitAndGiveEquipment') { $native++; continue }
        # The game destroys the old hands before it drops what they hold.
        if (($Real -or $Travel -or $Late) -and $stack -match 'Footlong\.Throwable\.GetFinalThrowVelocity .*\n.*Throwable\.Throw .*\n.*HoldingPhysicsStop') { $native++; continue }
        # The same, when the old level's item goes before the hand lets go of it.
        $before = $lines[[Math]::Max(0,$n - 3)..[Math]::Max(0,$n - 1)] -join "`n"
        if (($Real -or $Travel -or $Late) -and $before -match '\[Scene\] Loading finished, activating scene' -and
            $stack -match 'Footlong\.Interactable\.Dropped .*\n.*InteractionHand\.Drop .*\n.*GrabPoint\.OnDisable') { $native++; continue }
        # The same again, with the player gone before the empty hand moves back.
        if ($Late -and $stack -match 'Player\.GetUnoccludedPosition .*\n.*HandCollider\.TeleportTo .*\n.*InteractionHand\.Drop .*\n.*GrabPoint\.OnDisable') { $native++; continue }
        $lines[$n]
    })
    if ($native) { "$($run.Role): $native known base-game scene errors" }
    if ($alone -and $run.Role -notlike '*guest' -and $SourceSlot) {
        $count = foreach ($slot in $SourceSlot,(Join-Path $lab "OwnSaves\$($run.Role)\SaveData\Profile1")) {
            $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead("$slot\footlong.base\Inventory.json.gz"),[IO.Compression.CompressionMode]::Decompress)
            $reader = [IO.StreamReader]::new($zip)
            try { $data = ($reader.ReadToEnd() | ConvertFrom-Json -Depth 100).Data } finally { $reader.Dispose() }
            ($data.InventoryPages | ForEach-Object { @($_.items).Count } | Measure-Object -Sum).Sum + @($data.DumpQueue).Count
        }
        "$($run.Role): stored items $($count[0]) before, $($count[1]) after"
        if ($count[1] -lt $count[0]) { $failed += "$($run.Role): stored items were lost" }
    }
    if ($errors) { $failed += "$($run.Role): $($errors.Count) errors, first: $($errors[0])" }
    "$($run.Role): $loaded mods, log $($log.FullName)"
}
if ($failed) { throw ($failed -join [Environment]::NewLine) }
"PASS own saves in $([int]((Get-Date)-$started).TotalSeconds)s"
