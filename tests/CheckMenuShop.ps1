# Test-only sidecar. Build scripts/Build.ps1 and tests/BuildMenuExercise.ps1 first.
# Each run has two independent non-smoke menu loaders and one shared barrier folder.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$HostCheckpoint,[switch]$HeldScanner,[switch]$SwapRoles,[switch]$Travel,[switch]$NativeStarter,[switch]$ActiveQuit,[switch]$GrindDisconnect,[switch]$HeldItem,[switch]$Paid,
      [ValidateSet('Hoarding','Pocket','Fashion')][string]$Merchant)
if ($Paid -and !$HeldItem) { throw 'Paid requires Travel, GrindDisconnect and HeldItem.' }
if ($HeldItem -and (!$Travel -or !$GrindDisconnect)) { throw 'HeldItem requires Travel and GrindDisconnect.' }
if ($GrindDisconnect -and !$Travel) { throw 'GrindDisconnect requires Travel.' }
if ($Merchant) {
    if (!$SwapRoles -or $HeldScanner -or $ActiveQuit -or $NativeStarter -or $Travel) {
        throw 'Merchant requires SwapRoles alone.'
    }
    $Merchant = ('Hoarding','Pocket','Fashion' -eq $Merchant)[0]
}
if ($ActiveQuit -and ($NativeStarter -or $HeldScanner -or $Travel -or $SwapRoles)) { throw 'ActiveQuit requires a dedicated menu pair.' }
if ($NativeStarter -and (!$SwapRoles -or $HeldScanner -or $Travel)) { throw 'NativeStarter requires SwapRoles alone.' }
if ($Travel -and ($SwapRoles -or $HeldScanner)) { throw 'Travel requires a dedicated menu pair.' }
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Expected RETUBED beside ModDev.'
}
if ($HostCheckpoint -eq [guid]::Empty) { throw 'Provide a merchant release checkpoint.' }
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

function Get-MenuMerchantFlag([string]$Target) {
    $index = @{ Pocket=1; Fashion=2; Hoarding=3 }[$Target]
    if (!$index) { throw 'Unknown menu merchant.' }
    "extref://footlong.base/FacilityFlag/FoundMerchant_$($index)_$($Target)Meat"
}

function Assert-MenuCheckpoint([string]$Path) {
    # ShopProfiles validates exactly one saved rescue. Scope its expected key
    # to this call so native Starter checks retain their original meaning.
    if ($Merchant) { $starter = Get-MenuMerchantFlag $Merchant }
    Assert-ShopCheckpoint $Path $true
}

function Read-MenuSave([string]$Path) {
    Assert-ShopPath $Path
    $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($Path),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($gzip)
    try { $record = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if (($record.Version -isnot [int] -and $record.Version -isnot [long]) -or $record.Version -ne 0) {
        throw 'Invalid menu save version.'
    }
    $record.Data
}

function Assert-MenuMerchantDisk([string]$Profile,[bool]$Released,[bool]$Archive) {
    $path = Join-Path $Profile $nativeFile
    $flags = (Read-MenuSave $path).Flags
    if ($flags -isnot [pscustomobject]) { throw 'Invalid native menu flags.' }
    $entries = @($flags.PSObject.Properties | Where-Object { $_.Name -match '/(FoundMerchant_|CannedMeat)' })
    if ($entries.Count -ne [int]$Released -or ($Released -and ($entries[0].Name -cne (Get-MenuMerchantFlag $Merchant) -or
        ($entries[0].Value -isnot [int] -and $entries[0].Value -isnot [long]) -or $entries[0].Value -ne 2))) {
        throw 'Wrong native merchant rescue.'
    }
    if ($Archive) { return }
    $stores = Join-Path (Split-Path -Parent $path) 'Stores.json.gz'
    if (!(Test-Path -LiteralPath $stores -ErrorAction Stop)) { return }
    $stock = (Read-MenuSave $stores).storeStates
    if ($stock -isnot [pscustomobject] -or ($stock.PSObject.Properties.Name -match '/Store/(Store_Starter|StoreHub_[123]_(Pocket|Fashion|Hoarding)Meat)$')) {
        throw 'Native merchant stock changed.'
    }
}

function Assert-MenuRelease([string]$TestRoot,[guid]$Id) {
    # Load only the two pure proof readers. The release launcher is never run.
    $office = $Merchant -ne 'Hoarding'
    if ($office) {
        $scriptName='CheckOfficeRooms.ps1'; $kind='Office'; $release=$Merchant
        $seed=313008731; $levelSeed=2063655034
    } else {
        $scriptName='CheckHoardingMeat.ps1'; $kind='Hoarding'
        $seed=313011249; $levelSeed=1694457695
    }
    $errors = $null
    $tree = [Management.Automation.Language.Parser]::ParseFile("$TestRoot/$scriptName",[ref]$null,[ref]$errors)
    $functions = @($tree.FindAll({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -cin "Read-$($kind)Proof","Read-$($kind)Release"},$false))
    if ($errors -or $functions.Count -ne 2) { throw 'Missing merchant release readers.' }
    foreach ($fn in $functions) { . ([scriptblock]::Create($fn.Extent.Text)) }
    function Get-OfficeLogs([string]$Role) { $archiveLogs[$Role] }
    function Get-HoardingLogs([string]$Role) { $archiveLogs[$Role] }
    $archiveLogs = @{}
    $proofs = @{}
    foreach ($side in 'Host','Guest') {
        $profile = [IO.Path]::GetFullPath("$lab/Pair$side/profiles/$Id")
        Assert-MenuMerchantDisk $profile ($side -eq 'Host') $true
        $folder = "$lab/Pair$side/logs"
        Assert-ShopPath $folder
        $marker = "[Recomp] user data folder (-recomp-userdata): $profile"
        $logs = @(foreach ($file in Get-ChildItem -LiteralPath $folder -File -Filter 'player_*.log') {
            if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
            if (Select-String -LiteralPath $file.FullName -SimpleMatch $marker -Quiet) { $file }
        })
        if ($logs.Count -ne 1) { throw "Expected one archived $side merchant release." }
        Assert-ShopPath "$($logs[0].FullName).summary.txt"
        $archiveLogs[$side] = $logs[0]
        $proofs[$side] = if ($office) { Read-OfficeProof $side Both $profile @{} }
                         else { Read-HoardingProof $side Release $profile @{} }
    }
    foreach ($field in 'Placement','Rooms','Layout','Generation','Release') {
        if (!$proofs.Host.$field -or $proofs.Host.$field -cne $proofs.Guest.$field) {
            throw 'Mismatched paired merchant release.'
        }
    }
}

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
    if ($NativeStarter -and (Test-Path -LiteralPath "$root/profiles/$run" -ErrorAction Stop)) {
        throw 'Expected an unused native menu profile.'
    }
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
    if ($NativeStarter) {
        # Seed the disposable native profile only. The second host still starts with no co-op slot.
        $profile = "$root/profiles/$run"
        $file = Join-Path $profile $nativeFile
        Assert-ShopPath (Split-Path -Parent $file) -Create
        $record = @{ Version=0; Data=@{ Flags=@{ $starter=2 } } } | ConvertTo-Json -Depth 5 -Compress
        $stream = [IO.File]::Open($file,'CreateNew','Write','None')
        try {
            $zip = [IO.Compression.GZipStream]::new($stream,[IO.Compression.CompressionMode]::Compress)
            try {
                $bytes = [Text.Encoding]::UTF8.GetBytes($record)
                $zip.Write($bytes,0,$bytes.Length)
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
        Assert-ShopDisk $profile $true
    }
    if ($Side -eq 'Host') {
        # Non-smoke uses the lab parent shared by profiles, not a profile-local coop folder.
        $slot = "$root/coop/slot-1"
        Assert-ShopPath $slot -Create
        $copy = "$slot/WorkOrders.json.gz"
        [IO.File]::Copy($source,$copy,$false)
        Assert-MenuCheckpoint $copy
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
        RETUBED_COOP_SESSION=$run; RETUBED_COOP_DATA=$profile; RETUBED_MENU_EXERCISE=$run
        RETUBED_LOGS=[IO.Path]::GetFullPath("$Root/logs"); RECOMPLAUNCHER_DATA=$Root
    }
    if ($Paid) { $settings.RETUBED_MENU_PAID = $run }
    if ($HeldItem) { $settings.RETUBED_MENU_HELD_ITEM = $run }
    if ($GrindDisconnect) { $settings.RETUBED_MENU_GRIND_DISCONNECT = $run }
    if ($Travel) { $settings.RETUBED_MENU_TRAVEL = $run }
    if ($Merchant) { $settings.RETUBED_MENU_MERCHANT = $Merchant }
    if ($ActiveQuit) { $settings.RETUBED_MENU_ACTIVE_QUIT = $run }
    if ($NativeStarter) { $settings.RETUBED_MENU_NATIVE_STARTER = $run }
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

# Failure diagnostics are deliberately lossy. Never echo filenames, launcher
# output, room selectors, profile identifiers or exception text from the game.
function Get-MenuBarrierHint {
    try {
        Assert-ShopPath $barriers
        $latest = Get-ChildItem -LiteralPath $barriers -Force -File -ErrorAction Stop |
            Where-Object { $_.Name -cmatch '\A(Host\.[12]\.code|(Host|Guest)\.[12]\.(active|facility|retired|quit|grinding|detached|recovered|rejoined))\z' } |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
        if (!$latest) { return 'none' }
        return ($latest.Name -creplace '\.code$','.ready')
    } catch { return 'unavailable' }
}

function Get-MenuFailureHint([string]$Root) {
    try {
        Assert-ShopPath "$Root/logs"
        $files = @(Get-ChildItem -LiteralPath "$Root/logs" -File -Filter 'player_*.log' -ErrorAction Stop)
        if ($files.Count -ne 1) { return 'log-unavailable' }
        Assert-ShopPath $files[0].FullName
        $reader = [IO.File]::OpenText($files[0].FullName)
        try {
            while ($null -ne ($line = $reader.ReadLine())) {
                if ($line -cnotmatch '^\[(Error|Fatal)\s*:\s*MenuExercise72\]\s+(.*)$') { continue }
                switch -Regex ($Matches[2]) {
                    'Panel approach failed|Missing active panel volume' { return 'panel-approach' }
                    'Campaign screen not ready: panel=False' { return 'panel-inactive' }
                    'Campaign screen (not ready|never became ready)|Missing campaign panel' { return 'campaign-screen' }
                    'No unlocked return grinder|Invalid native Hub handle|Host extraction was not accepted' { return 'extraction' }
                    'Merchant fault|leaked Hub projection' { return 'shop-projection' }
                    'Timed out or cancelled' { return 'timeout-or-cancel' }
                    default { return 'companion-error' }
                }
            }
        } finally { $reader.Dispose() }
        return 'no-companion-error'
    } catch { return 'log-unavailable' }
}

function Invoke-MenuPair([hashtable]$PairRoots,[int]$GuestDelaySeconds=12) {
    $jobs = @{}
    $timeout = if ($Travel) { 320 } else { 200 }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        while ($true) {
            if ($timer.Elapsed.TotalSeconds -gt $timeout) { throw 'Menu pair timed out.' }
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
                    # Active shutdown lets the host finish before the guest sees its receipt.
                    if ($ActiveQuit) {
                        if (!(Test-Path -LiteralPath "$barriers/$side.1.quit" -PathType Leaf) -or
                            !(Test-Path -LiteralPath "$barriers/Host.1.quit" -PathType Leaf)) {
                            throw "$side exited without a menu quit receipt."
                        }
                    } else {
                        foreach ($peer in $roles) {
                            if (!(Test-Path -LiteralPath "$barriers/$peer.2.retired" -PathType Leaf)) {
                                throw "$side exited before both menu retirements."
                            }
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
        $latest = Get-MenuBarrierHint
        foreach ($side in 'Host','Guest') {
            $job = $jobs[$side]
            if (!$job) { continue }
            if (!$job.Process.WaitForExit([int][math]::Max(0,30000-$stop.ElapsedMilliseconds))) {
                Write-Warning "$side menu launcher still active. Keep the lab idle." -WarningAction Continue
                continue
            }
            $exit = [int]$job.Process.ExitCode
            $hint = Get-MenuFailureHint $PairRoots[$side]
            Write-Warning "Menu $side launcher exit=$exit latest=$latest diagnostic=$hint" -WarningAction Continue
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
    $expected = if ($ActiveQuit) { 5 } elseif ($GrindDisconnect) { 13 } elseif ($Travel) { 9 } else { 10 }
    if ($entries.Count -ne $expected) { throw 'Wrong menu barrier count.' }
    foreach ($file in $entries) {
        Assert-ShopPath $file.FullName
        if ($file.PSIsContainer -or $file.LastWriteTimeUtc -lt $Started -or $file.LastWriteTimeUtc -gt $now) {
            throw 'Stale menu barrier.'
        }
        $value = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file.FullName))
        if ($file.Name -cmatch '^Host\.[12]\.code$') {
            if ($value -cnotmatch '\A0000001[1-9][0-9]{4}\z') { throw 'Wrong private menu selector.' }
        } elseif ($file.Name -cnotmatch '^(Host|Guest)\.[12]\.(active|retired|facility|quit|grinding|detached|recovered|rejoined)$' -or $value -cne $run) {
            throw 'Foreign menu barrier.'
        }
        $times[$file.Name] = $file.LastWriteTimeUtc
    }
    if ($ActiveQuit -or $Travel) {
        $previous = $Started
        $groups = 'Host.1.code','Host.1.active Guest.1.active'
        if ($ActiveQuit) {
            $groups += 'Host.1.quit','Guest.1.quit'
        } else {
            if ($GrindDisconnect) {
                $groups += 'Host.1.grinding','Guest.1.detached','Host.1.recovered','Guest.1.rejoined'
            }
            $groups += 'Host.1.facility Guest.1.facility','Host.2.active Guest.2.active','Guest.2.retired','Host.2.retired'
        }
        foreach ($group in $groups) {
            $latest = $previous
            foreach ($name in $group.Split(' ')) {
                $time = $times[$name]
                if (!$time -or $time -lt $previous) {
                    if ($ActiveQuit) { throw 'Wrong menu quit barrier order.' }
                    throw 'Wrong menu travel barrier order.'
                }
                if ($time -gt $latest) { $latest = $time }
            }
            $previous = $latest
        }
        return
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
    Assert-MenuCheckpoint "$($PairRoots.Host)/coop/slot-1/WorkOrders.json.gz"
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

function Assert-MenuTravel([string]$Side,[string[]]$Lines,[hashtable]$Proof) {
    $history = @($Lines -cmatch '^\[History\] (Saved run|Could not save)')
    if ($Side -eq 'Host') {
        if ($history.Count -ne 1 -or $history[0] -cnotmatch '^\[History\] Saved run biome=\d+ stage=0 died=False score=-?\d+$') {
            throw 'Invalid menu travel history.'
        }
    } elseif ($history.Count) { throw 'Unexpected guest travel history.' }
    $events = @($Lines -creplace '^\[Info\s*:\s*Multiplayer by LionManOfGod\]\s*','' |
        Where-Object { $_ -cmatch '^\[(MenuShop|MenuTravel|Scanner|GrindTrial|GrindItem|GrindPay)\]|^\[Hub\] (Hosting from respawner station|Private unicast room joined|PASS guest emerged from central respawner)|^\[Campaign\] (Generated|Host started|Party extracting|Party changed before launch|Leaving .*scoreboard|Squad wiped|Facility Shuffle)|^Reopened co-op Hub' -or
            ($GrindDisconnect -and $_ -cmatch '^\[Campaign\] Loading host campaign|^\[Facility\] Beginning level generation') })
    $at = 0
    $number = '-?[1-9][0-9]*'
    $starterValue = if ($Side -eq 'Host') { 2 } else { 1 }
    if ($Side -eq 'Host') {
        if ($events[$at++] -cne '[Hub] Hosting from respawner station.') { throw 'Missing menu host.' }
    } elseif ($events[$at++] -cne '[Hub] Private unicast room joined.' -or
              $events[$at++] -cne '[Hub] PASS guest emerged from central respawner.') { throw 'Missing private guest arrival.' }
    if ($events[$at++] -cnotmatch "^\[MenuShop\] active role=$Side cycle=1 scene=($number) store=($number) merchant=($number) actor=($number) tills=2$") {
        throw "Invalid $Side menu travel start."
    }
    $first = $Matches
    if ($GrindDisconnect) {
        $attempt = if ($Side -eq 'Host') {
            if ($HeldItem) {
                if ($Paid) {
                    [int]$price = 0
                    if ($events[$at++] -cnotmatch '^\[GrindPay\] funded price=([1-9][0-9]{0,9}) unlock=True$' -or
                        ![int]::TryParse($Matches[1],[ref]$price)) { throw 'Invalid paid grind funding.' }
                }
                [int]$itemId = 0
                [int]$bodyId = 0
                if ($events[$at++] -cnotmatch "^\[GrindItem\] held hand=Left item=($number) body=($number) collisions=True$" -or
                    ![int]::TryParse($Matches[1],[ref]$itemId) -or ![int]::TryParse($Matches[2],[ref]$bodyId) -or
                    $itemId -eq $bodyId) { throw 'Invalid held grind item.' }
                $heldKey = "item=$itemId body=$bodyId"
                "[GrindItem] suppressed $heldKey collisions=False noDrop=True noGrab=True"
            }
            if ($Paid) { "[GrindPay] reserved attempt=1 available=0 disk=$price" }
            '[GrindTrial] accepted attempt=1 player=True seed=False'
            '[Campaign] Party changed before launch. Returning to the Hub station.'
            if ($HeldItem) {
                "[GrindItem] restored $heldKey collisions=True held=True"
                "[GrindItem] PASS $heldKey timers=expired regrab=True drops=2 source=Player removed=True"
            }
            if ($Paid) { "[GrindPay] cancelled available=$price disk=$price" }
            '[GrindTrial] recovered attempt=1 departed=True starts=0 extruded=True'
        } else {
            '[GrindTrial] guest station disconnect attempt=1'
            '[GrindTrial] guest retired attempt=1'
            '[Hub] Private unicast room joined.'
            '[Hub] PASS guest emerged from central respawner.'
        }
        foreach ($entry in $attempt) {
            if ($events[$at++] -cne $entry) { throw "Invalid $Side interrupted grind." }
        }
        if ($events[$at++] -cne "[GrindTrial] rejoined role=$Side profile=True stream=True") {
            throw "Invalid $Side grind rejoin."
        }
    }
    if ($Side -eq 'Host' -and ($events[$at++] -cne "[MenuTravel] launch role=Host seed=-2000510018 free=$(!$Paid)" -or
        ($Paid -and $events[$at++] -cne "[GrindPay] reserved attempt=2 available=0 disk=$price") -or
        $events[$at++] -cne '[Campaign] Host started through native campaign menu.')) { throw 'Invalid host menu launch.' }
    if ($GrindDisconnect -and (($Side -eq 'Guest' -and $events[$at++] -cne '[Campaign] Loading host campaign seed=-2000510018') -or
        $events[$at++] -cne '[Facility] Beginning level generation of extref://footlong.base/FLevel_Bunker1_UpperReach and seed 1662047190. Weather is extref:///')) {
        throw "Invalid $Side generation after grind retry."
    }
    $generated = $events[$at++]
    if ($generated -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=extref://footlong\.base/FLevel_Bunker1_UpperReach rooms=[1-9]\d* layout=(?!00000000)[0-9A-F]{8}$' -or
        ($Paid -and $Side -eq 'Host' -and $events[$at++] -cne "[GrindPay] PASS charges=1 available=0 disk=0 backup=$price solo=True") -or
        $events[$at++] -cne "[MenuTravel] facility role=$Side stage=0 starter=$starterValue eligible=False rooms=0" -or
        ($Side -eq 'Host' -and $events[$at++] -cnotmatch '^\[MenuTravel\] pull role=Host exit=[1-9]\d* available=True$')) {
        throw "Invalid $Side menu facility."
    }
    if ($events[$at++] -cne '[Campaign] Party extracting to Hub.' -or
        $events[$at++] -cne '[Campaign] Leaving extraction scoreboard for Hub.' -or
        $events[$at++] -cne 'Reopened co-op Hub after extraction.' -or
        ($Side -eq 'Guest' -and $events[$at++] -cne '[Hub] PASS guest emerged from central respawner.')) {
        throw "Invalid $Side menu extraction."
    }
    $key = "role=$Side cycle=2"
    if ($events[$at++] -cnotmatch "^\[MenuShop\] active $key scene=($number) store=($number) merchant=($number) actor=($number) tills=2$") {
        throw "Invalid $Side returned shop."
    }
    foreach ($n in 1..4) {
        if ($Matches[$n] -eq $first[$n]) { throw "Stale $Side returned object." }
    }
    $identity = "scene=$($Matches[1]) store=$($Matches[2]) merchant=$($Matches[3])"
    if ($events[$at++] -cne "[MenuTravel] PASS returned role=$Side fresh=True profile=True campaign=True mask=2" -or
        $events[$at++] -cne "[MenuShop] disconnect $key" -or
        $events[$at++] -cne "[MenuShop] PASS retired $key $identity neutral=True actorGone=True tills=2" -or
        $at -ne $events.Count) { throw "Invalid $Side returned campaign." }
    if ($Proof.ContainsKey($Side) -or ($Proof.Count -and $generated -cnotin $Proof.Values)) { throw 'Mismatched menu travel pair.' }
    $Proof[$Side] = $generated
}

function Assert-MenuQuit([string]$Side,[string]$Root,[string[]]$Events) {
    $slot = "$Root/coop/slot-1"
    if (($Side -eq 'Guest' -and $Events.Count -ne 1) -or ($Side -eq 'Host' -and $Events.Count -ne 2)) { throw "Invalid $Side menu shutdown." }
    if ($Side -eq 'Guest') {
        if ($Events[0] -cne '[MenuQuit] PASS role=Guest cycle=1 host=True' -or
            (Test-Path -LiteralPath $slot -ErrorAction Stop)) { throw 'Invalid guest quit receipt.' }
        return
    }
    if ($Events[0] -cne '[MenuQuit] request role=Host cycle=1 connected=True' -or
        $Events[1] -cnotmatch '^\[MenuQuit\] PASS role=Host cycle=1 saves=1 teardown=0 before=([0-9A-F]{64}) after=([0-9A-F]{64})$') {
        throw 'Invalid host quit receipt.'
    }
    $before,$after = $Matches[1],$Matches[2]
    $primary = "$slot/WorkOrders.json.gz"
    Assert-ShopCheckpoint "$primary.bak" $true
    Assert-ShopCheckpoint $primary $true
    if ((Get-FileHash -LiteralPath "$primary.bak").Hash -cne $before -or
        (Get-FileHash -LiteralPath $primary).Hash -cne $after -or
        (Get-ChildItem -LiteralPath $slot -Force -Filter 'WorkOrders.pending*' -ErrorAction Stop)) {
        throw 'Wrong menu quit checkpoint or backup.'
    }
}

function Assert-MenuLog([string]$Side,[string]$Root,[datetime]$Started,[hashtable]$Proof) {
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
        ($lines -match '^\[(Error|Fatal)\s*:\s*(Multiplayer by LionManOfGod|MenuExercise72|BepInEx)|^\w[\w.]*Exception:|^\[(ShopRestore|ShopRepeat|HubShops|ShopGuard)\]|Recovered host work orders')) {
        throw "Unclean $Side menu trial."
    }
    if ((!$Paid -or $Side -ne 'Host') -and ($lines -cmatch '^\[GrindPay\]')) {
        throw "Unexpected $Side paid grind proof."
    }
    if ((!$HeldItem -or $Side -ne 'Host') -and ($lines -cmatch '^\[GrindItem\]')) {
        throw "Unexpected $Side held grind proof."
    }
    if (!$GrindDisconnect -and ($lines -cmatch '^\[GrindTrial\]|^\[Campaign\] Party changed before launch')) {
        throw "Unexpected $Side interrupted grind."
    }
    if (!$ActiveQuit -and ($lines -cmatch '^\[MenuQuit\]')) { throw "Unexpected $Side quit proof." }
    $network = @($lines -match '^\[MenuNetwork\]')
    if ($ActiveQuit) {
        $expected = "[MenuNetwork] PASS role=$Side setup=2 back=1 lan=1 privateLoopback=True external=0"
        $first = @($lines -cmatch '^\[Hub\] (Hosting from respawner station|Private unicast room joined)')
        if ($network.Count -ne 1 -or $network[0] -cne $expected -or $first.Count -ne 1 -or
            [array]::IndexOf($lines,$network[0]) -ge [array]::IndexOf($lines,$first[0])) {
            throw "Invalid $Side network setup proof."
        }
    } elseif ($network.Count) { throw "Unexpected $Side network setup proof." }
    if (!$NativeStarter -and ($lines -cmatch '^\[NativeStarter\]')) { throw "Unexpected $Side native proof." }
    if (!$Merchant -and ($lines -cmatch '^\[MenuMerchant\]')) { throw "Unexpected $Side merchant proof." }
    Assert-ShopDisk $profile ([bool]$NativeStarter)
    if ($Merchant) { Assert-MenuMerchantDisk $profile $false $false }
    if (Test-Path -LiteralPath "$profile/coop") { throw "Unexpected $Side smoke data." }
    if ($Travel) {
        Assert-MenuTravel $Side $lines $Proof
        Write-Host "PASS $Side menu travel $($log[0].Name)"
        return
    }
    if ($lines -cmatch '^\[Campaign\] Generated|^\[MenuTravel\]') { throw "Unclean $Side menu trial." }
    $events = @($lines -cmatch '^\[(MenuShop|Scanner|NativeStarter|MenuQuit|MenuMerchant)\]|^\[Hub\] (Hosting from respawner station|Private unicast room joined|PASS guest emerged from central respawner)')
    $at = 0
    $number = '-?[1-9][0-9]*'
    if ($NativeStarter) {
        if ($events[$at++] -cnotmatch "^\[NativeStarter\] original role=$Side cycle=1 raw=2 visible=True boxes=([1-9][0-9]*) actor=($number)$") {
            throw "Invalid $Side native baseline."
        }
        $boxes = $Matches[1]
        $originalActor = $Matches[2]
    }
    foreach ($cycle in 1,2) {
        $swapped = $SwapRoles -and $cycle -eq 2
        $role = if (!$swapped) { $Side } elseif ($Side -eq 'Host') { 'Guest' } else { 'Host' }
        if ($role -eq 'Host') {
            if ($events[$at++] -cne '[Hub] Hosting from respawner station.') { throw 'Missing menu host.' }
        } elseif ($events[$at++] -cne '[Hub] Private unicast room joined.' -or
            $events[$at++] -cne '[Hub] PASS guest emerged from central respawner.') { throw 'Missing private guest arrival.' }
        $prefix = "role=$role cycle=$cycle"
        $actorPattern = if ($NativeStarter) { $originalActor } elseif ($swapped) { '0' } else { $number }
        if ($events[$at++] -cnotmatch "^\[MenuShop\] active $prefix (scene=$number store=$number merchant=$number) actor=($actorPattern) tills=2$") {
            throw "Invalid $Side menu activation."
        }
        if ($ActiveQuit) {
            Assert-MenuQuit $Side $Root @($events | Select-Object -Skip $at)
            Write-Host "PASS $Side active menu shutdown"
            return
        }
        if ($cycle -eq 1) { $identity = $Matches[1]; $actor = $Matches[2] }
        elseif ($identity -cne $Matches[1] -or (!$NativeStarter -and $actor -ceq $Matches[2])) { throw "Wrong $Side menu identities." }
        if ($Merchant) {
            $bit = @{Pocket=4; Fashion=8; Hoarding=16}[$Merchant]
            $mask = if ($swapped) { 0 } else { $bit }
            if ($events[$at++] -cnotmatch "^\[MenuMerchant\] active $prefix target=$Merchant bit=$bit mask=$mask registered=([01])$") {
                throw "Invalid $Side merchant mask."
            }
            if ($cycle -eq 1) { $registration = $Matches[1] }
            elseif ($registration -cne $Matches[1]) { throw "Changed $Side merchant registration." }
        }
        if ($swapped -and $events[$at++] -cne "[MenuShop] PASS swapped $prefix profile=True fresh=True mask=0 stash=0 balance=0") {
            throw "Invalid $Side swapped campaign."
        }
        if ($NativeStarter -and $events[$at++] -cne "[NativeStarter] active $prefix raw=2 visible=$(!$swapped) boxes=$boxes") {
            throw "Invalid $Side native visibility."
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
        $cleanup = if ($NativeStarter) { 'original=True' } else { 'actorGone=True' }
        if ($events[$at++] -cne "[MenuShop] PASS retired $prefix $identity neutral=True $cleanup tills=2" -or
            ($NativeStarter -and $events[$at++] -cne "[NativeStarter] PASS restored $prefix raw=2 visible=True boxes=$boxes")) {
            throw "Invalid $Side menu retirement."
        }
        if ($Merchant -and $events[$at++] -cne "[MenuMerchant] PASS restored $prefix target=$Merchant registered=$registration locked=4") {
            throw "Invalid $Side merchant restoration."
        }
    }
    if ($events.Count -ne $at) { throw "Extra $Side menu proof." }
    Write-Host "PASS $Side menu proof $($log[0].Name)"
}

$active = Get-Process -Name RETUBED -ErrorAction SilentlyContinue | Where-Object { $_.Path -ne "$install\RETUBED.exe" }
if ($active) { throw 'Close the game before this isolated test.' }
foreach ($path in $python,"$game/launch.py","$game/winhttp.dll","$game/RETUBED.exe") {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing menu dependency: $path" }
}
Assert-MenuCheckpoint $source
Assert-MenuCompanion $project
try {
    foreach ($path in @($files.Values) + @($source)) {
        $stream = [IO.File]::Open($path,'Open','Read','Read')
        $pins.Add($stream)
        if (!$stream.Length) { throw 'Empty menu input.' }
    }
    if ($Merchant) { Assert-MenuRelease $PSScriptRoot $HostCheckpoint }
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
    Write-Host 'Isolated menu pair'
    try {
        Invoke-SoloGuard -Roots $protected -Action {
            $started = [datetime]::UtcNow
            if ($SwapRoles -and (Test-Path -LiteralPath "$($menuRoots.Guest)/coop" -ErrorAction Stop)) {
                throw 'Expected a fresh opposite host.'
            }
            Invoke-MenuPair -PairRoots $menuRoots
            Assert-MenuBarriers $started
            $proof = @{}
            foreach ($side in $roles) {
                Confirm-MenuLoader $menuRoots[$side]
                Assert-MenuLog $side $menuRoots[$side] $started $proof
            }
            Assert-MenuSlots $menuRoots
        }
    } finally {
        Assert-ShopPath $source
        if ((Get-FileHash -LiteralPath $source).Hash -cne $sourceHash) { throw 'Menu source changed.' }
    }
    if ($NativeStarter) { Write-Host 'PASS both native Starter sellers and box counts restored after a hidden second campaign.' }
    if ($Merchant) { Write-Host "PASS $Merchant release and reversed empty campaign with four native stores locked." }
    elseif ($SwapRoles) { Write-Host 'PASS reversed station roles with a fresh campaign and no co-op Starter unlock on the new host.' }
    if ($HeldScanner) { Write-Host 'PASS both peers deferred cleanup while holding the scanner and released it before rejoining.' }
    if ($Paid) { Write-Host 'PASS paid loadout reservation cancelled, then charged once with the original balance backed up.' }
    if ($HeldItem) { Write-Host 'PASS held magazine collision recovery, player drop and regrab before launch retry.' }
    if ($GrindDisconnect) { Write-Host 'PASS interrupted player grind, station rejoin and one successful retry.' }
    $route = if ($ActiveQuit) { 'active host quit with one final checkpoint and clean guest exit' } elseif ($Travel) { 'station to Upper Reach and back with a fresh shop' } else { 'same-scene station reconnect' }
    Write-Host "PASS $route, co-op SHA256=$($hashes['RetubedCoop.dll']) companion SHA256=$($hashes['MenuExercise72.dll'])"
} finally {
    foreach ($stream in $pins) { $stream.Dispose() }
}
