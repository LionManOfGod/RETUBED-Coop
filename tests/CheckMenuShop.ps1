# Test-only sidecar. Build scripts/Build.ps1 and tests/BuildMenuExercise.ps1 first.
# Each run has two independent non-smoke menu loaders and one shared barrier folder.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$HostCheckpoint,[switch]$HeldScanner,[switch]$SwapRoles)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Expected RETUBED beside ModDev.'
}
if ($HostCheckpoint -eq [guid]::Empty) { throw 'Provide a Starter release checkpoint.' }
$lab = [IO.Path]::GetFullPath("$project/build/lab")
$starter = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
$nativeFile = 'SaveData/Profile0/footlong.base/Flags.json.gz'
. "$PSScriptRoot/SoloGuard.ps1"
$game = "$install/recompdata/game"
$python = "$install/app/python/python.exe"
$run = [guid]::NewGuid().ToString('D')
$workspace = Join-Path $lab "menu-$run"
$barriers = Join-Path $workspace 'barriers'
$roles = 'Host','Guest'
$menuRoots = @{}
$files = [ordered]@{
    'RetubedCoop.dll'="$project/build/RetubedCoop.dll"
    'Concentus.dll'="$project/build/Concentus.dll"
    'MenuExercise72.dll'="$project/build/MenuExercise72.dll"
}
$hashes = @{}
$pins = [Collections.Generic.List[IO.FileStream]]::new()
$source = "$lab/PairHost/profiles/$HostCheckpoint/coop/slot-1/WorkOrders.json.gz"

. "$PSScriptRoot/ShopProfiles.ps1"

function Assert-MenuCompanion([string]$ProjectRoot) {
    $output = "$ProjectRoot/build/MenuExercise72.dll"
    $rebuild = 'Run ./tests/BuildMenuExercise.ps1 before launching the station exercise.'
    if (!(Test-Path -LiteralPath $output -PathType Leaf)) { throw "Missing menu companion. $rebuild" }
    $plugin = Get-Item -LiteralPath $output
    if (!$plugin.Length -or ($plugin.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Invalid menu companion. $rebuild"
    }
    foreach ($name in 'BuildMenuExercise.ps1','MenuExercise72/MenuExercise72.cs') {
        $inputFile = "$ProjectRoot/tests/$name"
        if (!(Test-Path -LiteralPath $inputFile -PathType Leaf)) { throw "Missing companion source $name." }
        $dependency = Get-Item -LiteralPath $inputFile
        if (!$dependency.Length -or $dependency.LastWriteTimeUtc -gt $plugin.LastWriteTimeUtc) {
            throw "Stale menu companion relative to $name. $rebuild"
        }
    }
}

function Confirm-MenuLoader([string]$Root) {
    $folder = "$Root/BepInEx/plugins"
    Assert-ShopPath $folder
    if (@(Get-ChildItem -LiteralPath $folder -Force).Count -ne $files.Count) { throw 'Unexpected menu plugin.' }
    foreach ($name in $files.Keys) {
        Assert-ShopPath "$folder/$name"
        if ((Get-FileHash -LiteralPath "$folder/$name").Hash -cne $hashes[$name]) { throw "Changed menu plugin $name." }
    }
}

function New-MenuRoot([string]$Side) {
    $root = [IO.Path]::GetFullPath("$workspace/Pair$Side/build/lab")
    foreach ($child in 'BepInEx/core','BepInEx/plugins','logs',"profiles/$run") {
        Assert-ShopPath "$root/$child" -Create
    }
    $core = "$install/recompdata/mods/BepInEx/core"
    foreach ($dll in Get-ChildItem -LiteralPath $core -File -Filter '*.dll') {
        [IO.File]::Copy($dll.FullName,"$root/BepInEx/core/$($dll.Name)",$false)
    }
    Assert-ShopPath "$root/BepInEx/core/BepInEx.Preloader.dll"
    foreach ($name in $files.Keys) { [IO.File]::Copy($files[$name],"$root/BepInEx/plugins/$name",$false) }
    Confirm-MenuLoader $root
    if ($Side -eq 'Host') {
        # Non-smoke uses the lab parent shared by profiles, not a profile-local coop folder.
        $slot = "$root/coop/slot-1"
        Assert-ShopPath $slot -Create
        $copy = "$slot/WorkOrders.json.gz"
        [IO.File]::Copy($source,$copy,$false)
        Assert-ShopCheckpoint $copy $true
        if ((Get-FileHash -LiteralPath $copy).Hash -cne $sourceHash) { throw 'Wrong menu checkpoint.' }
    }
    $root
}

function Get-MenuStartInfo([string]$Root) {
    if (!$Root -or $Root -cnotin $menuRoots.Values) { throw 'Unregistered menu loader.' }
    Assert-ShopPath $Root
    $profile = [IO.Path]::GetFullPath("$Root/profiles/$run")
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = [IO.Path]::GetFullPath($python)
    $info.WorkingDirectory = [IO.Path]::GetFullPath($game)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    # All path arguments are absolute, end in a filename or GUID and have no literal quotes.
    $flags = @([IO.Path]::GetFullPath("$game/launch.py"),'--hub','--desktop','--no-sound','--',
        '--doorstop-enabled','true','--doorstop-target-assembly',[IO.Path]::GetFullPath("$Root/BepInEx/core/BepInEx.Preloader.dll"),
        '-recomp-userdata',$profile,'-screen-fullscreen','0','-screen-width','960','-screen-height','540')
    $info.Arguments = '"' + ($flags -join '" "') + '"'
    $vars = $info.EnvironmentVariables
    foreach ($key in @($vars.Keys)) {
        if ($key -like 'RETUBED_*' -or $key -like 'DOORSTOP_*') { $vars.Remove($key) }
    }
    $settings = @{
        RETUBED_COOP_MENU='1'; RETUBED_COOP_SMOKE='0'; RETUBED_COOP_PAIR='0'
        RETUBED_COOP_CAMPAIGN='1'; RETUBED_COOP_SLOT='1'; RETUBED_COOP_RESUME='0'
        RETUBED_COOP_TAILSCALE='0'; RETUBED_COOP_BIND='127.0.0.1'; RETUBED_COOP_VOICE='Off'
        RETUBED_COOP_SESSION=$run; RETUBED_COOP_DATA=$profile; RETUBED_MENU_EXERCISE=$run; RETUBED_COOP_MENU_SHOPS=$run
        RETUBED_LOGS=[IO.Path]::GetFullPath("$Root/logs"); RECOMPLAUNCHER_DATA=$Root
    }
    if ($SwapRoles) { $settings.RETUBED_MENU_SWAP_ROLES = $run }
    if ($HeldScanner) { $settings.RETUBED_MENU_HELD_SCANNER = $run }
    foreach ($key in $settings.Keys) { $vars[$key] = $settings[$key] }
    $info
}

function Start-MenuLauncher([Diagnostics.ProcessStartInfo]$Info) {
    $process = [Diagnostics.Process]::Start($Info)
    @{ Process=$process; Output=$process.StandardOutput.ReadToEndAsync()
        Errors=$process.StandardError.ReadToEndAsync(); Done=$false }
}

function Invoke-MenuPair([hashtable]$PairRoots,[int]$GuestDelaySeconds=12) {
    $jobs = @{}
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        while ($true) {
            if ($timer.Elapsed.TotalSeconds -gt 200) { throw 'Menu pair timed out.' }
            foreach ($side in $roles) {
                if (!$jobs[$side]) {
                    if ($side -eq 'Guest' -and $timer.Elapsed.TotalSeconds -lt $GuestDelaySeconds) { continue }
                    $jobs[$side] = Start-MenuLauncher (Get-MenuStartInfo $PairRoots[$side])
                }
                $job = $jobs[$side]
                if (!$job.Done -and $job.Process.HasExited) {
                    if ($job.Process.ExitCode -ne 0 -or !$job.Output.Wait(3000) -or
                        $job.Output.Result -cnotmatch '(?m)^game exited, code 0\r?$') {
                        throw "$side menu launcher or game failed."
                    }
                    # The companion quits only after both second retirements.
                    foreach ($peer in $roles) {
                        if (!(Test-Path -LiteralPath "$barriers/$peer.2.retired" -PathType Leaf)) {
                            throw "$side exited before both menu retirements."
                        }
                    }
                    $job.Done = $true
                    if ($jobs.Count -ne 2) { throw 'Menu host exited before guest launch.' }
                }
            }
            if ($jobs.Host.Done -and $jobs.Guest.Done) { break }
            Start-Sleep -Milliseconds 200
        }
    } catch {
        # Only the two companion DLLs under this fresh GUID consume this signal.
        # Never kill a process by name or PID, or remove a profile that may be live.
        Assert-ShopPath $barriers
        if (!(Test-Path -LiteralPath "$barriers/abort")) {
            [IO.File]::Open("$barriers/abort",'CreateNew','Write','None').Dispose()
        }
        $stop = [Diagnostics.Stopwatch]::StartNew()
        foreach ($job in $jobs.Values) {
            if (!$job.Process.WaitForExit([int][math]::Max(0,30000-$stop.ElapsedMilliseconds))) {
                Write-Warning "A menu launcher is still active. Keep the lab idle and inspect $workspace."
            }
        }
        throw
    } finally {
        foreach ($job in $jobs.Values) { $job.Process.Dispose() }
    }
}


function Assert-MenuBarriers([datetime]$Started) {
    Assert-ShopPath $barriers
    $now = [datetime]::UtcNow
    $times = @{}
    $entries = @(Get-ChildItem -LiteralPath $barriers -Force)
    if ($entries.Count -ne 10) { throw 'Wrong menu barrier count.' }
    foreach ($file in $entries) {
        Assert-ShopPath $file.FullName
        if ($file.PSIsContainer -or $file.LastWriteTimeUtc -lt $Started -or $file.LastWriteTimeUtc -gt $now) {
            throw 'Stale menu barrier.'
        }
        $value = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file.FullName))
        if ($file.Name -cmatch '^Host\.[12]\.code$') {
            if ($value -cnotmatch '\A0000001[1-9][0-9]{4}\z') { throw 'Wrong private menu selector.' }
        } elseif ($file.Name -cnotmatch '^(Host|Guest)\.[12]\.(active|retired)$' -or $value -cne $run) {
            throw 'Foreign menu barrier.'
        }
        $times[$file.Name] = $file.LastWriteTimeUtc
    }
    foreach ($cycle in 1,2) {
        $code = $times["Host.$cycle.code"]
        $guestEnd = $times["Guest.$cycle.retired"]
        $hostEnd = $times["Host.$cycle.retired"]
        if (!$code -or !$guestEnd -or !$hostEnd -or $code -lt $Started -or $guestEnd -gt $hostEnd) {
            throw 'Wrong menu disconnect order.'
        }
        foreach ($side in $roles) {
            $active = $times["$side.$cycle.active"]
            if (!$active -or $active -lt $code -or $active -gt $guestEnd) { throw 'Wrong menu connection order.' }
        }
        $Started = $hostEnd
    }
}

function Assert-MenuSlots([hashtable]$PairRoots) {
    Assert-ShopCheckpoint "$($PairRoots.Host)/coop/slot-1/WorkOrders.json.gz" $true
    if (!$SwapRoles) { return }
    Assert-ShopCheckpoint "$($PairRoots.Guest)/coop/slot-1/WorkOrders.json.gz" $false
    $ids = [Collections.Generic.HashSet[guid]]::new()
    foreach ($side in 'Host','Guest') {
        foreach ($name in 'player.id','slot-1/campaign.id') {
            $file = "$($PairRoots[$side])/coop/$name"
            Assert-ShopPath $file
            if ([IO.FileInfo]::new($file).Length -ne 16) { throw "Invalid menu identity $side $name." }
            $id = [guid]::new([IO.File]::ReadAllBytes($file))
            if ($id -eq [guid]::Empty -or !$ids.Add($id)) { throw "Invalid menu identity $side $name." }
        }
    }
}

function Assert-MenuLog([string]$Side,[string]$Root,[datetime]$Started) {
    $profile = [IO.Path]::GetFullPath("$Root/profiles/$run")
    Assert-ShopPath "$Root/logs"
    $log = @(Get-ChildItem -LiteralPath "$Root/logs" -File -Filter 'player_*.log')
    if ($log.Count -ne 1) { throw "Expected one $Side menu log." }
    $path = $log[0].FullName
    foreach ($file in $path,"$path.summary.txt") {
        Assert-ShopPath $file
        if ([IO.File]::GetLastWriteTimeUtc($file) -lt $Started) { throw "Stale $Side menu log." }
    }
    $report = @(Get-Content -LiteralPath "$path.summary.txt" -TotalCount 3)
    $lines = @(Get-Content -LiteralPath $path)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($report.Count -ne 3 -or $report[0] -ne $path -or $report[1] -cne 'exceptions: 0 (0 distinct)' -or
        $report[2] -cne 'no crash' -or $paths.Count -ne 1 -or
        $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $profile" -or
        ($lines -match '^\[(Error|Fatal)\s*:\s*(RETUBED Co-op|MenuExercise72|BepInEx)|^\w[\w.]*Exception:|^\[(ShopRestore|ShopRepeat|HubShops|ShopGuard)\]|^\[Campaign\] Generated|Recovered host work orders')) {
        throw "Unclean $Side menu trial."
    }
    $events = @($lines -cmatch '^\[(MenuShop|Scanner)\]|^\[Hub\] (Hosting from respawner station|Private unicast room joined|PASS guest emerged from central respawner)')
    $at = 0
    $number = '-?[1-9][0-9]*'
    foreach ($cycle in 1,2) {
        $swapped = $SwapRoles -and $cycle -eq 2
        $role = if (!$swapped) { $Side } elseif ($Side -eq 'Host') { 'Guest' } else { 'Host' }
        if ($role -eq 'Host') {
            if ($events[$at++] -cne '[Hub] Hosting from respawner station.') { throw 'Missing menu host.' }
        } elseif ($events[$at++] -cne '[Hub] Private unicast room joined.' -or
            $events[$at++] -cne '[Hub] PASS guest emerged from central respawner.') { throw 'Missing private guest arrival.' }
        $prefix = "role=$role cycle=$cycle"
        $actorPattern = if ($swapped) { '0' } else { $number }
        if ($events[$at++] -cnotmatch "^\[MenuShop\] active $prefix (scene=$number store=$number merchant=$number) actor=($actorPattern) tills=2$") {
            throw "Invalid $Side menu activation."
        }
        if ($cycle -eq 1) { $identity = $Matches[1]; $actor = $Matches[2] }
        elseif ($identity -cne $Matches[1] -or $actor -ceq $Matches[2]) { throw "Wrong $Side menu identities." }
        if ($swapped -and $events[$at++] -cne "[MenuShop] PASS swapped $prefix profile=True fresh=True mask=0 stash=0 balance=0") {
            throw "Invalid $Side swapped campaign."
        }
        $holding = $HeldScanner -and $cycle -eq 1
        if ($holding -and $events[$at++] -cne "[Scanner] held $prefix hand=Left") {
            throw "Invalid $Side scanner grip."
        }
        if ($events[$at++] -cne "[MenuShop] disconnect $prefix") { throw "Invalid $Side menu disconnect." }
        if ($holding) {
            [int]$frames = 0
            if ($events[$at++] -cnotmatch "^\[Scanner\] pending $prefix frames=([1-9][0-9]{0,9}) ms=([1-9][0-9]{2,3})$" -or
                ![int]::TryParse($Matches[1],[ref]$frames) -or $frames -lt 2 -or [int]$Matches[2] -lt 500 -or
                $events[$at++] -cne "[Scanner] released $prefix source=Player") {
                throw "Invalid $Side pending scanner or release."
            }
        }
        if ($events[$at++] -cne "[MenuShop] PASS retired $prefix $identity neutral=True actorGone=True tills=2") {
            throw "Invalid $Side menu retirement."
        }
    }
    if ($events.Count -ne $at) { throw "Extra $Side menu proof." }
    Assert-ShopDisk $profile $false
    if (Test-Path -LiteralPath "$profile/coop") { throw "Unexpected $Side smoke data." }
    Write-Host "PASS $Side menu proof $($log[0].Name)"
}

$active = Get-Process -Name RETUBED -ErrorAction SilentlyContinue | Where-Object { $_.Path -ne "$install\RETUBED.exe" }
if ($active) { throw 'Close the game before this isolated test.' }
foreach ($path in $python,"$game/launch.py","$game/winhttp.dll","$game/RETUBED.exe") {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing menu dependency: $path" }
}
Assert-ShopCheckpoint $source $true
Assert-MenuCompanion $project
try {
    foreach ($path in @($files.Values) + @($source)) {
        $stream = [IO.File]::Open($path,'Open','Read','Read')
        $pins.Add($stream)
        if (!$stream.Length) { throw 'Empty menu input.' }
    }
    & "$PSScriptRoot/CheckLabBuild.ps1" -Project $project
    Assert-MenuCompanion $project
    foreach ($name in $files.Keys) { $hashes[$name] = (Get-FileHash -LiteralPath $files[$name]).Hash }
    $sourceHash = (Get-FileHash -LiteralPath $source).Hash
    $null = New-Item -ItemType Directory -Path $workspace -ErrorAction Stop
    Assert-ShopPath $workspace
    Assert-ShopPath $barriers -Create
    $protected = @(Get-SoloRoots -InstallRoot $install)
    foreach ($side in $roles) {
        $menuRoots[$side] = New-MenuRoot $side
        $protected += "$($menuRoots[$side])/userdata"
    }
    Write-Host "Isolated menu pair $run"
    try {
        Invoke-SoloGuard -Roots $protected -Action {
            $started = [datetime]::UtcNow
            if ($SwapRoles -and (Test-Path -LiteralPath "$($menuRoots.Guest)/coop" -ErrorAction Stop)) {
                throw 'Expected a fresh opposite host.'
            }
            Invoke-MenuPair -PairRoots $menuRoots
            Assert-MenuBarriers $started
            foreach ($side in $roles) {
                Confirm-MenuLoader $menuRoots[$side]
                Assert-MenuLog $side $menuRoots[$side] $started
            }
            Assert-MenuSlots $menuRoots
        }
    } finally {
        Assert-ShopPath $source
        if ((Get-FileHash -LiteralPath $source).Hash -cne $sourceHash) { throw 'Starter source changed.' }
    }
    if ($SwapRoles) { Write-Host 'PASS reversed station roles with a fresh campaign and no Starter unlock on the new host.' }
    if ($HeldScanner) { Write-Host 'PASS both peers deferred cleanup while holding the scanner and released it before rejoining.' }
    Write-Host "PASS same-scene station reconnect, co-op SHA256=$($hashes['RetubedCoop.dll']) companion SHA256=$($hashes['MenuExercise72.dll'])"
} finally {
    foreach ($stream in $pins) { $stream.Dispose() }
}
