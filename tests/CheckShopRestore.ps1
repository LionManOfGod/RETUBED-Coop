# Disposable mixed local progress. Each role starts a native Hub from a fresh profile.
[CmdletBinding(DefaultParameterSetName='Local')]
param(
    [Parameter(ParameterSetName='Local')][switch]$GuestOnly,
    [Parameter(ParameterSetName='Local')][ValidateSet('Host','Guest')][string]$RescuedRole,
    [Parameter(ParameterSetName='Slot',Mandatory)][guid]$HostCheckpoint,
    [Parameter(ParameterSetName='Slot')][switch]$Checkout,
    [Parameter(ParameterSetName='Slot')][switch]$Repeat,
    [Parameter(ParameterSetName='Cold',Mandatory)][guid]$ReplayCheckout,
    [Parameter(ParameterSetName='Empty',Mandatory)][switch]$EmptyHostSlot
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
$lab = [IO.Path]::GetFullPath("$project/build/lab")
$starter = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
$nativeFile = 'SaveData/Profile0/footlong.base/Flags.json.gz'
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Shop restoration requires the game beside ModDev.'
}
# Pair mode assigns RECOMPLAUNCHER_DATA separately to each loader.
# Detect a fallback to its default userdata instead of the requested profile.
$roots = @(
    Get-SoloRoots -InstallRoot $install
    foreach ($role in 'Host','Guest') { [IO.Path]::GetFullPath("$lab/Pair$role/userdata") }
)
$cases = @('Host','Guest')
$cold = $PSCmdlet.ParameterSetName -eq 'Cold'
if ($cold) {
    if ($ReplayCheckout -eq [guid]::Empty) { throw 'Invalid completed checkout profile.' }
    . "$PSScriptRoot/ShopCold.ps1"
    $cases = @('Slot')
}
if ($GuestOnly -and !$RescuedRole) { $RescuedRole = 'Guest' }
if ($PSCmdlet.ParameterSetName -eq 'Slot') {
    if ($Checkout -and $Repeat) { throw 'Run shop repeat separately from checkout.' }
    if ($HostCheckpoint -eq [guid]::Empty) { throw 'Invalid host checkpoint profile.' }
    $cases = @('Slot')
}
if ($PSCmdlet.ParameterSetName -eq 'Empty') {
    if (!$EmptyHostSlot) { throw 'Invalid empty host slot selection.' }
    $cases = @('Empty')
}
if ($RescuedRole) { $cases = @($cases -eq $RescuedRole) }

# Walk from the filesystem root, including existing installation and lab parents.
# Never write to an existing native profile or follow a junction into another tree.
function Assert-ShopPath([string]$Path,[switch]$Create) {
    $full = [IO.Path]::GetFullPath($Path)
    if (!$full.StartsWith($lab + [IO.Path]::DirectorySeparatorChar,[StringComparison]::Ordinal)) {
        throw 'Invalid shop lab path.'
    }
    $current = [IO.Path]::GetPathRoot($full)
    foreach ($part in $full.Substring($current.Length).Split([IO.Path]::DirectorySeparatorChar)) {
        $current = [IO.Path]::Combine($current,$part)
        if ($Create -and !(Test-Path -LiteralPath $current)) {
            if ($current.Length -lt $lab.Length) { throw 'Missing project parent.' }
            $null = New-Item -ItemType Directory -Path $current -ErrorAction Stop
        }
        $attributes = [IO.File]::GetAttributes($current)
        if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe shop lab link.' }
    }
}

function New-ShopProfile([guid]$Id,[ValidateSet('Host','Guest')][string]$Role,[bool]$Unlocked) {
    if ($Id -eq [guid]::Empty) { throw 'Invalid shop profile ID.' }
    $parent = [IO.Path]::GetFullPath("$lab/Pair$Role/profiles")
    Assert-ShopPath $parent -Create
    $profile = Join-Path $parent $Id.ToString('D')
    $null = New-Item -ItemType Directory -Path $profile -ErrorAction Stop
    Assert-ShopPath $profile
    if ($Unlocked) {
        $file = Join-Path $profile $nativeFile
        Assert-ShopPath (Split-Path -Parent $file) -Create
        $record = @{ Version=0; Data=@{ Flags=@{ $starter=2 } } } | ConvertTo-Json -Depth 5 -Compress
        $stream = [IO.File]::Open($file,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try {
            $zip = [IO.Compression.GZipStream]::new($stream,[IO.Compression.CompressionMode]::Compress)
            try {
                $bytes = [Text.Encoding]::UTF8.GetBytes($record)
                $zip.Write($bytes,0,$bytes.Length)
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
    }
    $profile
}

function Assert-ShopCheckpoint([string]$Path,[bool]$Unlocked) {
    Assert-ShopPath $Path
    $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($Path),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($zip)
    try { $record = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    $data = $record.Data
    if (($record.Version -isnot [int] -and $record.Version -isnot [long]) -or $record.Version -ne 0 -or
        $data.CoopFlags -isnot [pscustomobject] -or $data.ObjectiveProgress -isnot [pscustomobject] -or
        $data.RunningWorkOrdersRefs -isnot [array]) { throw 'Invalid shop orders checkpoint.' }
    foreach ($name in 'TransientWorkOrdersProcTemplate','CoopReceipts','CoopRolls') {
        if ($data.$name -isnot [array] -or $data.$name.Length) { throw 'Unexpected procedural shop orders.' }
    }
    $entries = @($data.CoopFlags.PSObject.Properties | Where-Object { $_.Name -match '/(FoundMerchant_|CannedMeat)' })
    if ($Unlocked) {
        if ($entries.Count -ne 1 -or $entries[0].Name -cne $starter -or
            ($entries[0].Value -isnot [int] -and $entries[0].Value -isnot [long]) -or
            $entries[0].Value -ne 2) { throw 'Expected only the saved Starter merchant.' }
    } elseif ($entries.Count) { throw 'Unexpected merchant in empty host slot.' }
}

function Assert-ShopDisk([string]$Profile,[bool]$Unlocked) {
    $file = Join-Path $Profile $nativeFile
    Assert-ShopPath $file
    $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($zip)
    try { $record = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($record.Version -ne 0 -or $record.Data.Flags -isnot [pscustomobject]) { throw 'Invalid native shop flag save.' }
    $entry = $record.Data.Flags.PSObject.Properties[$starter]
    if ($Unlocked) {
        if (!$entry -or $entry.Name -cne $starter -or ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or
            $entry.Value -ne 2) { throw 'Lost native Starter rescue.' }
    } elseif ($entry) { throw 'Native Starter flag no longer absent.' }

    # Projected stock can be saved independently of Flags. A fresh locked
    # profile must have no native Starter entry, including empty stock.
    if ($Unlocked) { return }
    $stores = Join-Path (Split-Path -Parent $file) 'Stores.json.gz'
    try { Assert-ShopPath $stores }
    catch [IO.FileNotFoundException] { return }
    $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($stores),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($zip)
    try { $stock = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if (($stock.Version -isnot [int] -and $stock.Version -isnot [long]) -or
        $stock.Version -ne 0 -or $stock.Data.storeStates -isnot [pscustomobject]) {
        throw 'Invalid native shop stock save.'
    }
    if ($stock.Data.storeStates.PSObject.Properties['extref://footlong.base/Store/Store_Starter']) {
        throw 'Projected Starter stock leaked to a locked profile.'
    }
}

# Instance IDs can be signed. Link the same seller and all local guest boxes
# to this exact native Starter store, independent of enumeration order.
function Assert-ShopBaseline([string]$Role,[bool]$Visible,[string]$StoreLine,[string[]]$Lines) {
    $id = '-?[1-9][0-9]*'
    $identity = 'extref://footlong.base/ID_StarterMeat'
    $actor = if ($Visible) { $id } else { 'none' }
    $pattern = "^\[HubShops\] role=$Role store=($id) def=extref://footlong\.base/Store/Store_Starter " +
        "self=$Visible hierarchy=$Visible enabled=True reset=True merchant=($id) identity=$([regex]::Escape($identity)) " +
        "actor=($actor) listed=(0|[1-9][0-9]*) bound=(0|[1-9][0-9]*) tills=2$"
    if ($StoreLine -cnotmatch $pattern) { throw "Invalid $Role native Starter seller." }
    $store,$npc,$actor,$listed,$bound = $Matches[1],$Matches[2],$Matches[3],$Matches[4],$Matches[5]
    $first = [array]::IndexOf($Lines,$StoreLine)
    $last = [array]::IndexOf($Lines,"[HubShops] role=$Role inventory complete")
    if ($first -lt 0 -or $last -le $first -or
        ($Lines[($last+1)..($Lines.Length-1)] -cmatch '^\[HubShops\]')) { throw "Invalid $Role native Starter census order." }
    $Lines = $Lines[($first+1)..($last-1)]
    $seller = @($Lines -cmatch "^\[HubShops\] role=$Role spawner=\S+ identity=$([regex]::Escape($identity)) ")
    $registered = if ($Visible) { 'True' } else { '(True|False)' }
    if ($seller.Count -ne 1 -or $seller[0] -cnotmatch (
        "^\[HubShops\] role=$Role spawner=$npc identity=$([regex]::Escape($identity)) parent=$store " +
        "self=True hierarchy=$Visible enabled=True registered=$registered actor=$actor actorActive=$Visible$")) {
        throw "Invalid $Role native Starter spawner."
    }
    if ($Visible -and $Role -eq 'Host') { return } # Native host restock may still be in flight.
    $boxes = @($Lines -cmatch "^\[HubShops\] role=$Role box=\S+ store=$store ")
    if ($listed -cne $bound -or "$($boxes.Count)" -cne $bound -or ($boxes.Count -gt 0) -ne $Visible) {
        throw "Invalid $Role native Starter inventory."
    }
    $seenBoxes = [Collections.Generic.HashSet[string]]::new()
    foreach ($line in $boxes) {
        if ($line -cnotmatch ("^\[HubShops\] role=$Role box=($id) store=$store parent=(none|$id) " +
            "self=True hierarchy=True enabled=True product=extref://\S+ quantity=[1-9][0-9]* purchasable=True purchased=False$") -or
            !$seenBoxes.Add($Matches[1])) { throw "Invalid $Role native Starter box." }
    }
}

function Assert-ShopSale([string]$Role,[string[]]$Lines) {
    $trace = @($Lines -cmatch '^\[ShopSale\]|^\[Store\] (PASS (checkout|insufficient|fresh scan|uncollected)|Interrupted funded|Reaching box|Testing box)|^\[ShopRestore\] PASS connected ')
    $guest = $Role -eq 'Guest'
    $count = if ($guest) { 3 } else { 9 }
    $first = if ($guest) { 'Reaching' } else { 'Testing' }
    $suffix = if ($guest) { '' } else { ' aligned=True denied=False' }
    if ($trace.Count -ne $count -or
        $trace[0] -cnotmatch "^\[Store\] $first box=([1-9]\d*) product=2439917064 price=([1-9]\d*)$suffix$") {
        throw "Unexpected $Role Starter checkout."
    }
    $box,$price = $Matches[1],$Matches[2]
    if (!$guest -and ($trace[1] -cne '[Store] PASS insufficient funds rejected' -or
        $trace[2] -cne '[Store] Interrupted funded scan before debit.' -or
        $trace[3] -cne '[ShopSale] PASS repeated pending scan refused' -or
        $trace[4] -cne '[Store] PASS fresh scan after interrupted checkout with wallet and stock intact' -or
        $trace[5] -cne '[Store] PASS uncollected sale restored once before pickup.' -or
        $trace[6] -cnotmatch '^\[ShopSale\] PASS Starter before=([1-9]\d*) after=([1-9]\d*) reopens=2 receipts=0$' -or
        [int]$Matches[1] -ne 1 + [int]$Matches[2])) { throw 'Invalid Starter payment sequence.' }
    if ($trace[-2] -cnotmatch "^\[Store\] PASS checkout box=$box product=2439917064 item=([1-9]\d*) price=$price$" -or
        $Matches[1] -eq $box -or $trace[-1] -cne "[ShopRestore] PASS connected role=$Role local=absent visible=True") {
        throw "Invalid $Role Starter delivery."
    }
    $sales[$Role] = $trace[-2]
}

function Assert-RepeatBarriers([string]$Folder,[guid]$Session,[datetime]$Started) {
    Assert-ShopPath $Folder
    $names = 'Host.retired','Guest.retired','Host.listening'
    if (@(Get-ChildItem -LiteralPath $Folder -Force).Count -ne $names.Count) { throw 'Invalid shop repeat barrier set.' }
    $latest = $Started
    $now = [datetime]::UtcNow
    foreach ($name in $names) {
        $file = Join-Path $Folder $name
        Assert-ShopPath $file
        $stamp = [IO.File]::GetLastWriteTimeUtc($file)
        if ($stamp -lt $Started -or $stamp -gt $now -or ($name -eq 'Host.listening' -and $stamp -lt $latest) -or
            [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file)) -cne $Session.ToString('D')) {
            throw 'Invalid shop repeat barrier.'
        }
        if ($stamp -gt $latest) { $latest = $stamp }
    }
}

function Assert-ShopLog([string]$Role,[string]$Profile,[string]$Owner,[hashtable]$Previous) {
    $folder = "$lab/Pair$Role/logs"
    Assert-ShopPath $folder
    $new = @(Get-ChildItem -LiteralPath $folder -Filter player_*.log -File |
        Where-Object { !$Previous.ContainsKey($_.FullName) })
    if ($new.Count -ne 1) { throw "Expected one fresh $Role shop log." }
    $file = $new[0].FullName
    Assert-ShopPath $file
    Assert-ShopPath "$file.summary.txt"
    $report = @(Get-Content -LiteralPath "$file.summary.txt" -TotalCount 3)
    $lines = @(Get-Content -LiteralPath $file)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($report.Count -ne 3 -or $report[0] -ne $file -or $report[1] -cne 'exceptions: 0 (0 distinct)' -or
        $report[2] -cne 'no crash' -or $paths.Count -ne 1 -or
        $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $Profile" -or
        ($lines -match '^\[(Error|Fatal)\s*:\s*RETUBED Co-op\]|^\w[\w.]*Exception:|^\[Campaign\] Generated')) {
        throw "Invalid $Role shop session."
    }
    if ($Repeat) {
        # One process and profile, exactly two complete native censuses. Distinct
        # slices keep duplicate events in one cycle from satisfying the other.
        $starts = @(for ($i=0; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -cmatch '^\[HubShops\] role=\w+ session=') { $i }
        })
        if ($starts.Count -ne 2 -or ($lines -cmatch '^\[(ShopSale|ShopCold|ShopGrip|Store)\]')) {
            throw "Invalid $Role repeat sessions."
        }
        $identity = @{}
        $split = $starts[1]
        Assert-ShopCycle $Role $Profile $Owner $lines[0..($split-1)] 1 $identity
        Assert-ShopCycle $Role $Profile $Owner $lines[$split..($lines.Count-1)] 2 $identity
        # Setup is allowed only on the first connection. Include the interval
        # after retirement and before the second native inventory census.
        $retired = $false
        foreach ($line in $lines) {
            if ($line.StartsWith("[ShopRepeat] PASS retired role=$Role cycle=1 ")) { $retired = $true }
            if ($retired -and $line -cmatch '^STORE: .*Coop stock template|^\[Stash\] Fixture objects=') {
                throw "Invalid $Role repeat stock reroll or stash seed."
            }
        }
    } else {
        if ($lines -cmatch '^\[ShopRepeat\]') { throw "Unexpected $Role shop repeat." }
        Assert-ShopCycle $Role $Profile $Owner $lines
    }
}

function Assert-ShopCycle([string]$Role,[string]$Profile,[string]$Owner,[string[]]$Lines,[int]$Cycle,[hashtable]$Identity) {
    $id = Split-Path -Leaf $Profile
    $visible = $Owner -eq 'Empty' -or $Role -eq $Owner
    $shared = $Owner -in 'Host','Slot'
    if ($Owner -in 'Slot','Empty') {
        $expected = [int]($Role -eq 'Host' -and $Owner -eq 'Slot')
        if (@($lines -ceq '[Orders] Restored host work orders.').Count -ne $expected -or
            ($lines -match 'Recovered host work orders')) { throw 'Invalid shop checkpoint restoration.' }
        if ($expected) {
            $ordered = @($lines -cmatch '^\[ShopRestore\] PASS (native|connected) |^\[Orders\] Restored host work orders\.$')
            if ($ordered.Count -ne 3 -or $ordered[1] -cne '[Orders] Restored host work orders.') {
                throw 'Invalid shop checkpoint restoration order.'
            }
        }
    }
    $raw = if ($visible) { '2' } else { 'absent' }
    $lower = $Role.ToLowerInvariant()
    $events = @($lines -cmatch '^\[(ShopRestore|HubNPC)\]|^\[HubShops\] role=\w+ (session=|def=\S+/Store_Starter |store=\S+ def=\S+/Store_Starter |inventory complete)')
    if ($events.Count -ne 9 -or
        $events[0] -cnotmatch "^\[HubShops\] role=$Role session=$id scene=-?\d+ stores=5 defs=5 tills=10 boxes=\d+ spawners=[1-9]\d* flagsLoaded=True$" -or
        $events[1] -cne "[HubShops] role=$Role def=extref://footlong.base/Store/Store_Starter instances=1 flag=$starter raw=$raw initial=1" -or
        $events[2] -cnotmatch "^\[HubShops\] role=$Role store=-?\d+ def=extref://footlong\.base/Store/Store_Starter self=$visible hierarchy=$visible enabled=True .* tills=2$" -or
        $events[3] -cne "[HubShops] role=$Role inventory complete" -or
        $events[4] -cne "[ShopRestore] PASS native role=$Role local=$raw visible=$visible" -or
        $events[5] -cne "[HubNPC] PASS $lower hidden" -or
        $events[6] -cne "[ShopRestore] PASS connected role=$Role local=$raw visible=$shared" -or
        $events[7] -cne "[HubNPC] PASS $lower original visibility restored" -or
        $events[8] -cne "[ShopRestore] PASS restored role=$Role local=$raw visible=$visible") {
        throw "Invalid $Role shop restoration evidence."
    }
    $guards = @($lines -cmatch '^\[ShopGuard\]')
    if ($shared -and !$visible) {
        if ($guards.Count -ne 1 -or
            $guards[0] -cne "[ShopGuard] PASS role=$Role foreignChild=refused heldLink=refused unchanged=True" -or
            [array]::IndexOf($lines,$guards[0]) -le [array]::IndexOf($lines,$events[6]) -or
            [array]::IndexOf($lines,$guards[0]) -ge [array]::IndexOf($lines,$events[7])) {
            throw "Invalid $Role merchant guard replay."
        }
    } elseif ($guards.Count) { throw "Unexpected $Role merchant guard replay." }
    Assert-ShopBaseline $Role $visible $events[2] $lines
    if ($Cycle) {
        $ids = '-?[1-9][0-9]*'
        if ($events[0] -cnotmatch " scene=($ids) ") { throw "Invalid $Role repeat scene." }
        $scene = $Matches[1]
        if ($events[2] -cnotmatch " store=($ids) .* merchant=($ids) ") { throw "Invalid $Role repeat store." }
        $components = "scene=$scene store=$($Matches[1]) merchant=$($Matches[2])"
        $suffix = "role=$Role cycle=$Cycle $components"
        $trace = @($lines -cmatch '^\[(ShopRepeat|ShopGuard|ShopRestore|HubNPC)\]')
        if ($trace.Count -ne 8 -or $trace[3] -cne $guards[0] -or
            $trace[4] -cnotmatch "^\[ShopRepeat\] joined $suffix actor=($ids) tills=2$" -or
            $trace[7] -cne "[ShopRepeat] PASS retired $suffix neutral=True actorGone=True tills=2") {
            throw "Invalid $Role repeat cycle $Cycle."
        }
        $actor = $Matches[1]
        if ($Cycle -eq 1) {
            $Identity.Components = $components
            $Identity.Actor = $actor
        } elseif ($Identity.Components -cne $components -or $Identity.Actor -ceq $actor) {
            throw "Invalid $Role repeat identity."
        }
    }
    if ($Checkout) { Assert-ShopSale $Role $lines }
    if ($cold) { Assert-ColdLog $Role $lines $Profile $replay }
}

# The guard invokes the action in a child scope. Keep the manifest on failure too.
$archiveState = @{ Original = $null; Checkpoint = $null }
$prior = @{}
$plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
try {
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
            $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
            $prior[$entry.Name] = $entry.Value
            [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
        }
    }
    Invoke-SoloGuard -Roots $roots -Action {
        foreach ($selected in $cases) {
            $id = [guid]::NewGuid()
            if ($cold) {
                $archiveState.Original = @(Get-ColdManifest $ReplayCheckout)
                $replay = New-ColdReplay $ReplayCheckout $id $archiveState.Original
                $env:RETUBED_COOP_TRIAL_STORE = '0'
                $env:RETUBED_COOP_TRIAL_PURCHASE = 'read'
                $env:RETUBED_COOP_TRIAL_SHOP_COLD = $id.ToString('D')
                $env:RETUBED_COOP_PURCHASE_LAB = $replay.Folder
            }
            $profiles = @{}
            $previous = @{}
            foreach ($side in 'Host','Guest') {
                if ($cold) { $profiles[$side] = [IO.Path]::GetFullPath("$lab/Pair$side/profiles/$id") }
                else { $profiles[$side] = New-ShopProfile $id $side ($side -eq $selected -or $selected -eq 'Empty') }
                $folder = "$lab/Pair$side/logs"
                Assert-ShopPath $folder -Create
                foreach ($file in Get-ChildItem -LiteralPath $folder -Filter player_*.log -File) {
                    $previous[$file.FullName] = $true
                }
            }
            $checkpoint = Join-Path $profiles.Host 'coop/slot-1/WorkOrders.json.gz'
            if ($selected -in 'Slot','Empty') {
                $env:RETUBED_COOP_TRIAL_HOST_STOCK = '1'
                if ($selected -eq 'Slot' -and !$cold) {
                    $source = [IO.Path]::GetFullPath("$lab/PairHost/profiles/$HostCheckpoint/coop/slot-1/WorkOrders.json.gz")
                    Assert-ShopCheckpoint $source $true
                    if ($Repeat) {
                        $archiveState.Checkpoint = Get-FileHash -LiteralPath $source
                        $barriers = "$lab/shop-repeat-$id"
                        $null = New-Item -ItemType Directory -Path $barriers -ErrorAction Stop
                        Assert-ShopPath $barriers
                        $env:RETUBED_COOP_TRIAL_SHOP_REPEAT = $id.ToString('D')
                    }
                    Assert-ShopPath (Split-Path -Parent $checkpoint) -Create
                    [IO.File]::Copy($source,$checkpoint,$false)
                    Assert-ShopCheckpoint $checkpoint $true
                    if ((Get-FileHash -LiteralPath $source).Hash -cne (Get-FileHash -LiteralPath $checkpoint).Hash) {
                        throw 'Shop checkpoint copy mismatch.'
                    }
                }
            }
            if ($Checkout) {
                $sales = @{}
                $env:RETUBED_COOP_TRIAL_STORE = '1'
            }
            $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
            $env:RETUBED_COOP_TRIAL_GIVE = 'hidden'
            $env:RETUBED_COOP_TRIAL_HUB_SHOPS = $id.ToString('D')
            $env:RETUBED_COOP_TRIAL_SHOP_RESCUED = $selected.ToLowerInvariant()
            $started = [datetime]::UtcNow
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $id
            foreach ($side in 'Host','Guest') {
                Assert-ShopLog $side $profiles[$side] $selected $previous
                Assert-ShopDisk $profiles[$side] ($side -eq $selected -or $selected -eq 'Empty')
            }
            if ($selected -in 'Slot','Empty') {
                Assert-ShopCheckpoint $checkpoint ($selected -eq 'Slot')
                if ($cold) {
                    Assert-ColdResult $replay $started
                    Assert-ColdSource $ReplayCheckout $archiveState.Original
                    Write-Host 'PASS cold Starter pickup retry, unchanged payment and source profiles.'
                }
                if ($Checkout) {
                    if ($sales.Count -ne 2 -or $sales.Guest -cne $sales.Host) { throw 'Starter delivery disagreement.' }
                    Write-Host 'PASS projected Starter checkout, retry and repeated shelf checks.'
                    Write-Host "[ShopArchive] sale=$id"
                }
                if ($Repeat) {
                    Assert-RepeatBarriers $barriers $id $started
                    Write-Host 'PASS two Starter shop connections and cleanups in the same Hub on both peers.'
                }
                Write-Host "PASS Starter shop restored after disconnect in independent $selected case."
            } else {
                Write-Host "PASS Starter shop restored after disconnect with $selected locally rescued."
            }
        }
    }
} finally {
    $plugin.Dispose()
    foreach ($key in 'SEED','GIVE','HUB_SHOPS','SHOP_RESCUED','HOST_STOCK','STORE','PURCHASE','SHOP_COLD','SHOP_REPEAT') {
        [Environment]::SetEnvironmentVariable("RETUBED_COOP_TRIAL_$key",[NullString]::Value)
    }
    [Environment]::SetEnvironmentVariable("RETUBED_COOP_PURCHASE_LAB",[NullString]::Value)
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    if ($cold -and $archiveState.Original) { Assert-ColdSource $ReplayCheckout $archiveState.Original }
    if ($archiveState.Checkpoint) {
        Assert-ShopPath $archiveState.Checkpoint.Path
        if ((Get-FileHash -LiteralPath $archiveState.Checkpoint.Path).Hash -cne $archiveState.Checkpoint.Hash) {
            throw 'Shop repeat source checkpoint changed.'
        }
    }
}
