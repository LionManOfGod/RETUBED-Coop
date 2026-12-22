# Only a synthetic install. No native launch or user profiles.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$leaf = 'shop-restore-' + [guid]::NewGuid().ToString('N')
$synthetic = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $leaf)).FullName
$fake = "$synthetic/ModDev/Coop"
$prior = @{}
$starter = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
$seen = [Collections.Generic.HashSet[guid]]::new()

function Write-CheckpointFixture([string]$path,[string]$variant) {
    $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $path))
    $flags = @{}
    if ($variant -ne 'empty') { $flags[$starter] = 2 }
    if ($variant -eq 'wrongType') { $flags[$starter] = '2' }
    if ($variant -eq 'extraMerchant') { $flags['extref://footlong.base/FacilityFlag/FoundMerchant_1_PocketMeat'] = 2 }
    $data = @{CoopFlags=$flags; ObjectiveProgress=@{}; RunningWorkOrdersRefs=@();
        CoopReceipts=@(); CoopRolls=@(); TransientWorkOrdersProcTemplate=@()}
    if ($variant -eq 'receipt') { $data.CoopReceipts = @('wrong') }
    $gzip = [IO.Compression.GZipStream]::new([IO.File]::Create($path),[IO.Compression.CompressionMode]::Compress)
    $writer = [IO.StreamWriter]::new($gzip)
    try { $writer.Write((@{Version=0;Data=$data} | ConvertTo-Json -Depth 5 -Compress)) }
    finally { $writer.Dispose() }
}

function Test-ShopCase([string]$problem,[string]$failure,[string]$only='Host',[switch]$GuestOnly) {
    $trace = [Collections.Generic.List[string]]::new()
    $reason = $null
    $parameters = @{}
    if ($GuestOnly) { $parameters.GuestOnly = $true }
    if ($only -eq 'Slot') {
        $profile = [guid]::NewGuid()
        $parameters.HostCheckpoint = $profile
        if ($problem -like 'sale*') { $parameters.Checkout = $true }
        if ($problem -like 'repeat*') { $parameters.Repeat = $true }
        $sourceFixture = [IO.Path]::GetFullPath("$fake/build/lab/PairHost/profiles/$profile/coop/slot-1/WorkOrders.json.gz")
        Write-CheckpointFixture $sourceFixture $problem
        $originalHash = (Get-FileHash -LiteralPath $sourceFixture).Hash
    } elseif ($only -eq 'Empty') { $parameters.EmptyHostSlot = $true }
    elseif ($only) { $parameters.RescuedRole = $only }
    if ($GuestOnly -and !$only) { $only = 'Guest' }
    try { $proof = & "$tests/CheckShopRestore.ps1" @parameters 6>&1 }
    catch { $reason = $_.Exception.Message }
    if ($failure) {
        if (!$reason -or !$reason.StartsWith($failure)) { throw "Unexpected $problem outcome ($reason)." }
    } elseif ($reason -or @($proof -match '^PASS Starter shop restored').Count -ne $(if ($only) {1} else {2})) {
        throw "Missing shop proof ($reason)."
    }
    if (!$failure -and $parameters.Repeat -and @($proof -match '^PASS two Starter shop connections').Count -ne 1) {
        throw 'Missing second shop restoration.'
    }
    $expected = if ($only) { "guard $($only.ToLowerInvariant()) end" } else { 'guard host guest end' }
    if ($only -eq 'Slot' -and (Get-FileHash -LiteralPath $sourceFixture).Hash -cne $originalHash) {
        throw 'Source profile changed.'
    }
    if ($problem -in 'wrongType','extraMerchant','receipt') { $expected = 'guard end' }
    if (($trace -join ' ') -cne $expected) { throw 'Wrong guard ordering.' }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
    foreach ($key in $prior.Keys) {
        if ($key -ne 'RETUBED_ROOT' -and [Environment]::GetEnvironmentVariable($key) -cne 'inherited') {
            throw "Unrestored environment setting $key."
        }
    }
}

try {
    foreach ($key in 'RETUBED_ROOT','RETUBED_COOP_TRIAL_SHOP_RESCUED','RETUBED_COOP_TRIAL_GIVE',
        'RETUBED_COOP_TRIAL_HUB_SHOPS','RETUBED_COOP_TRIAL_SHOP_REPEAT','RETUBED_COOP_TRIAL_HOST_STOCK','RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_OTHER') {
        $prior[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,'inherited')
    }
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    $tests = [IO.Directory]::CreateDirectory("$fake/tests").FullName
    $scripts = [IO.Directory]::CreateDirectory("$fake/scripts").FullName
    $dummy = Join-Path ([IO.Directory]::CreateDirectory("$fake/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](1,2,3))
    Copy-Item -LiteralPath "$PSScriptRoot/CheckShopRestore.ps1","$PSScriptRoot/ShopProfiles.ps1" -Destination $tests
    Set-Content -LiteralPath "$tests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $synthetic) { throw 'Wrong test install.' }
    'protected'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if ($Roots.Count -ne 3 -or $Roots[0] -ne 'protected' -or
        $Roots[1] -ne [IO.Path]::GetFullPath("$fake/build/lab/PairHost/userdata") -or
        $Roots[2] -ne [IO.Path]::GetFullPath("$fake/build/lab/PairGuest/userdata")) { throw 'Missing guard.' }
    $trace.Add('guard')
    try { & $Action } finally { $trace.Add('end') }
}
'@
    Set-Content -LiteralPath "$scripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[guid]$Session)
$owner = $env:RETUBED_COOP_TRIAL_SHOP_RESCUED
if (!$Pair -or !$Campaign -or $owner -cnotin 'host','guest','slot','empty' -or !$seen.Add($Session) -or
    $env:RETUBED_COOP_TRIAL_GIVE -cne 'hidden' -or $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or
    $env:RETUBED_COOP_TRIAL_HUB_SHOPS -cne $Session.ToString('D') -or (Test-Path Env:RETUBED_COOP_TRIAL_OTHER)) {
    throw 'Incorrect shop launch.'
}
if (($problem -like 'sale*') -ne ($env:RETUBED_COOP_TRIAL_STORE -ceq '1')) { throw 'Wrong store trial mode.' }
if ($owner -in 'slot','empty') {
    if ($env:RETUBED_COOP_TRIAL_HOST_STOCK -cne '1') { throw 'Missing host mode.' }
    $primary = [IO.Path]::GetFullPath("$fake/build/lab/PairHost/profiles/$Session/coop/slot-1/WorkOrders.json.gz")
    if ($owner -eq 'slot') {
        if ($primary -eq $sourceFixture -or (Get-FileHash -LiteralPath $primary).Hash -cne $originalHash) {
            throw 'Wrong saved shop checkpoint.'
        }
        if ($problem -eq 'lostSlot') { Write-CheckpointFixture $primary empty }
    } else {
        if (Test-Path -LiteralPath (Split-Path -Parent $primary)) { throw 'Unexpected initial host slot.' }
        if ($problem -eq 'leakedSlot') { Write-CheckpointFixture $primary slot }
        else { Write-CheckpointFixture $primary empty }
    }
} elseif (Test-Path Env:RETUBED_COOP_TRIAL_HOST_STOCK) { throw 'Leaked host mode.' }
$repeatTrial = $problem -like 'repeat*'
if ($repeatTrial) {
    $barrierDir = "$fake/build/lab/shop-repeat-$Session"
    if ($env:RETUBED_COOP_TRIAL_SHOP_REPEAT -cne "$Session" -or $owner -cne 'slot' -or
        !(Test-Path -LiteralPath $barrierDir -PathType Container) -or (Get-ChildItem -LiteralPath $barrierDir -Force)) {
        throw 'Wrong shop repeat setup.'
    }
    foreach ($name in 'Guest.retired','Host.retired','Host.listening') {
        if ($problem -eq 'repeatMissing' -and $name -eq 'Guest.retired') { continue }
        $value = if ($problem -eq 'repeatWrongId' -and $name -eq 'Host.retired') { [guid]::NewGuid() } else { $Session }
        [IO.File]::WriteAllText("$barrierDir/$name","$value")
    }
    if ($problem -eq 'repeatStale') { [IO.File]::SetLastWriteTimeUtc("$barrierDir/Host.listening",[datetime]::UtcNow.AddDays(-1)) }
    if ($problem -eq 'repeatExtra') { [IO.File]::WriteAllText("$barrierDir/extra","$Session") }
} elseif (Test-Path Env:RETUBED_COOP_TRIAL_SHOP_REPEAT) { throw 'Leaked repeat fixture.' }
$trace.Add($owner)
foreach ($role in 'Host','Guest') {
    $active = $owner -eq $role -or $owner -eq 'empty'
    $visible = $owner -in 'host','slot'
    $lower = $role.ToLowerInvariant()
    $raw = if ($active) { '2' } else { 'absent' }
    $folder = [IO.Path]::GetFullPath("$fake/build/lab/Pair$role/profiles/$Session")
    $file = Join-Path $folder 'SaveData/Profile0/footlong.base/Flags.json.gz'
    if ($active) {
        $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
        $reader = [IO.StreamReader]::new($zip)
        try { $obj = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        if ($obj.Version -ne 0 -or $obj.Data.Flags.'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat' -ne 2) {
            throw 'Missing seeded profile.'
        }
    } elseif (Test-Path -LiteralPath $file) { throw 'Unexpected native save on locked profile.' }
    if (!$active -or ($role -eq 'Guest' -and $problem -eq 'lost')) {
        $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $file))
        $zip = [IO.Compression.GZipStream]::new([IO.File]::Create($file),[IO.Compression.CompressionMode]::Compress)
        $writer = [IO.StreamWriter]::new($zip)
        $flags = @{}
        if ($problem -eq 'leak' -and $role -eq 'Guest') { $flags[$starter] = 1 }
        try { $writer.Write((@{Version=0; Data=@{Flags=$flags}} | ConvertTo-Json -Depth 5 -Compress)) }
        finally { $writer.Dispose() }
    }
    if ($problem -ne 'withoutStock') {
        $stores = Join-Path (Split-Path -Parent $file) 'Stores.json.gz'
        $states = @{'extref://footlong.base/Store/StoreHub_4_FestiveMeat'=@{boxes=@()}}
        if ($active -or $problem -eq "stock$role") {
            $states['extref://footlong.base/Store/Store_Starter'] = @{boxes=@()}
        }
        if ($problem -eq 'malformedStock' -and !$active) { $states = @() }
        $zip = [IO.Compression.GZipStream]::new([IO.File]::Create($stores),[IO.Compression.CompressionMode]::Compress)
        $writer = [IO.StreamWriter]::new($zip)
        try { $writer.Write((@{Version=0; Data=@{storeStates=$states}} | ConvertTo-Json -Depth 6 -Compress)) }
        finally { $writer.Dispose() }
    }
    $stamp = [datetime]::new(2026,12,22,0,0,0,[DateTimeKind]::Utc).AddSeconds($seen.Count)
    $log = [IO.Path]::GetFullPath("$fake/build/lab/Pair$role/logs/player_$($stamp.ToString('yyyyMMdd_HHmmss',[cultureinfo]::InvariantCulture)).log")
    $actor = if (!$active) { 'none' } elseif ($problem -eq 'positiveIds') { '17991' } else { '-55' }
    $count = if (!$active) { 0 } elseif ($role -eq 'Guest') { if ($problem -eq 'positiveIds') { 3 } else { 2 } } else { 0 }
    $identity = 'extref://footlong.base/ID_StarterMeat'
    $lines = @(
        "[Recomp] user data folder (-recomp-userdata): $folder"
        "[HubShops] role=$role session=$Session scene=-854 stores=5 defs=5 tills=10 boxes=4 spawners=7 flagsLoaded=True"
        "[HubShops] role=$role def=extref://footlong.base/Store/Store_Starter instances=1 flag=$starter raw=$raw initial=1"
        "[HubShops] role=$role store=123 def=extref://footlong.base/Store/Store_Starter self=$active hierarchy=$active enabled=True reset=True merchant=42 identity=$identity actor=$actor listed=$count bound=$count tills=2"
        "[HubShops] role=$role inventory complete"
        "[ShopRestore] PASS native role=$role local=$raw visible=$active"
        if ($role -eq 'Host' -and $owner -eq 'slot' -and $problem -ne 'noRestore') {
            '[Orders] Restored host work orders.'
            if ($problem -eq 'backup') { '[Orders] Recovered host work orders from the previous checkpoint.' }
        }
        "[HubNPC] PASS $lower hidden"
        if ($problem -like 'sale*') {
            if ($role -eq 'Host') {
                '[Store] Testing box=3 product=2439917064 price=420 aligned=True denied=False'
                '[Store] PASS insufficient funds rejected'
                '[Store] Interrupted funded scan before debit.'
                if ($problem -ne 'saleRepeat') { '[ShopSale] PASS repeated pending scan refused' }
                '[Store] PASS fresh scan after interrupted checkout with wallet and stock intact'
                '[Store] PASS uncollected sale restored once before pickup.'
                $after = if ($problem -eq 'saleCount') { 12 } else { 11 }
                "[ShopSale] PASS Starter before=12 after=$after reopens=2 receipts=0"
            } else { '[Store] Reaching box=3 product=2439917064 price=420' }
            $unit = if ($role -eq 'Guest' -and $problem -eq 'saleMismatch') { 19 } else { 18 }
            "[Store] PASS checkout box=3 product=2439917064 item=$unit price=420"
            if ($problem -eq 'saleDuplicate') { "[Store] PASS checkout box=3 product=2439917064 item=$unit price=420" }
        }
        "[ShopRestore] PASS connected role=$role local=$raw visible=$visible"
        "[HubNPC] PASS $lower original visibility restored"
        "[ShopRestore] PASS restored role=$role local=$raw visible=$active"
    )
    if ($role -eq 'Host' -and $problem -eq 'earlyRestore') { $lines[5],$lines[6] = $lines[6],$lines[5] }
    if ($role -eq 'Guest') {
        switch ($problem) {
            'stale' { $lines[1] = $lines[1].Replace($Session.ToString(),[guid]::NewGuid().ToString()) }
            'wrongRaw' { $lines[2] = $lines[2].Replace('raw=absent','raw=1') }
            'wrongView' { $lines[7] = $lines[7].Replace('visible=True','visible=False') }
            'late' { $lines[7],$lines[8] = $lines[8],$lines[7] }
            'duplicate' { $lines += $lines[9] }
            'missing' { $lines = $lines[0..8] }
        }
    }
    $marker = "[ShopGuard] PASS role=$role foreignChild=refused heldLink=refused unchanged=True"
    if ($visible -and !$active -and $problem -ne "noGuard$role") {
        if ($problem -eq 'wrongGuard') { $marker = $marker.Replace("role=$role","role=Other") }
        if ($problem -eq 'heldGuard') { $marker = $marker.Replace('heldLink=refused','heldLink=allowed') }
        if ($problem -eq 'lateGuard') { $lines += $marker }
        else {
            $lines = @(foreach ($line in $lines) {
                $line
                if ($line.StartsWith('[ShopRestore] PASS connected ')) { $marker }
            })
        }
        if ($problem -eq 'doubleGuard') { $lines += $marker }
    } elseif ($problem -eq 'nativeGuard') { $lines += $marker }
    $detail = @(
        "[HubShops] role=$role spawner=42 identity=$identity parent=123 self=True hierarchy=$active enabled=True registered=$active actor=$actor actorActive=$active"
        for ($i=1; $i -le $count; $i++) {
            "[HubShops] role=$role box=-$i store=123 parent=none self=True hierarchy=True enabled=True product=extref://footlong.base/Item_$i quantity=$i purchasable=True purchased=False"
        }
        "[HubShops] role=$role box=-201 store=124 parent=none self=True hierarchy=True enabled=True product=extref://footlong.base/Festive quantity=1 purchasable=True purchased=False"
    )
    if ($role -eq 'Guest') {
        switch ($problem) {
            'noActor' { $lines[3] = $lines[3].Replace('actor=-55','actor=none') }
            'wrongActor' { $detail[0] = $detail[0].Replace('actor=-55','actor=22') }
            'badParent' { $detail[0] = $detail[0].Replace('parent=123','parent=124') }
            'noRegistration' { $detail[0] = $detail[0].Replace('registered=True','registered=False') }
            'zeroStock' {
                $lines[3] = $lines[3].Replace('listed=2 bound=2','listed=0 bound=0')
                $detail = $detail[0,-1]
            }
            'changedCount' { $lines[3] = $lines[3].Replace('listed=2','listed=1') }
            'lostBox' { $detail[1] = $detail[1].Replace('store=123','store=999') }
            'duplicateBox' { $detail[1] = $detail[2] }
            'boughtBox' { $detail[1] = $detail[1].Replace('purchased=False','purchased=True') }
            'lockedBox' { $detail[-1] = $detail[-1].Replace('store=124','store=123') }
            'lockedActor' { $lines[3] = $lines[3].Replace('actor=none','actor=44') }
        }
    }
    $lines = $lines[0..3] + $detail + $lines[4..($lines.Count-1)]
    if ($role -eq 'Guest' -and $problem -eq 'lateCensus') { $lines += $detail[1] }
    if ($repeatTrial) {
        $native = $lines[1..($lines.Count-1)]
        $lines = @(
            $lines[0]
            foreach ($cycle in 1,2) {
                if ($cycle -eq 2 -and $problem -eq 'repeatOnce') { continue }
                if ($cycle -eq 2 -and $role -eq 'Host' -and $problem -eq 'repeatEarlyRoll') {
                    'STORE: placed item M1911A1 on shelf Coop stock template'
                }
                $actorId = if ($cycle -eq 1 -or $problem -eq 'repeatActor') { -36 } else { 875 }
                $suffix = "role=$role cycle=$cycle scene=-854 store=123 merchant=42"
                foreach ($line in $native) {
                    if ($cycle -eq 2 -and $problem -eq 'repeatOrders' -and $line.StartsWith('[Orders]')) { continue }
                    $line
                    if ($line.StartsWith('[ShopGuard]')) {
                        "[ShopRepeat] joined $suffix actor=$actorId tills=2"
                    }
                }
                if ($cycle -eq 1 -and $role -eq 'Host') {
                    'STORE: placed item M1911A1 on shelf Coop stock template'
                    '[Stash] Fixture objects=1 groups=0 supported=True'
                }
                if ($cycle -eq 2 -and $role -eq 'Host' -and $problem -eq 'repeatReroll') {
                    'STORE: placed item M1911A1 on shelf Coop stock template'
                }
                if ($cycle -eq 2 -and $role -eq 'Guest' -and $problem -eq 'repeatReseed') {
                    '[Stash] Fixture objects=1 groups=0 supported=True'
                }
                if ($cycle -eq 2 -and $problem -eq 'repeatMissingEnd') { continue }
                "[ShopRepeat] PASS retired $suffix neutral=True actorGone=True tills=2"
            }
        )
        if ($role -eq 'Guest') {
            $mid = [int](($lines.Count-1)/2)+1
            switch ($problem) {
                'repeatScene' { $lines = $lines[0..($mid-1)] + ($lines[$mid..($lines.Count-1)] -replace 'scene=-854','scene=71') }
                'repeatGuard' { $lines = $lines[0..($mid-1)] + ($lines[$mid..($lines.Count-1)] -notmatch '^\[ShopGuard\]') }
                'repeatDirty' { $lines[-1] = $lines[-1].Replace('neutral=True','neutral=False') }
                'repeatStore' { $lines[-1] = $lines[-1].Replace('store=123','store=999') }
                'repeatSwap' { $lines[-1],$lines[-2] = $lines[-2],$lines[-1] }
                'repeatSold' { $lines += '[Store] PASS checkout' }
                'repeatDuplicate' { $lines += $lines[-1] }
            }
        }
    }
    if ($problem -eq 'unexpectedRepeat') { $lines += '[ShopRepeat] joined' }
    [IO.File]::WriteAllLines($log,[string[]]$lines)
    [IO.File]::WriteAllLines("$log.summary.txt",[string[]]@($log,'exceptions: 0 (0 distinct)','no crash'))
}
'@
    Test-ShopCase withoutStock '' Host
    Test-ShopCase stockGuest 'Projected Starter stock leaked to a locked profile.' Host -GuestOnly
    Test-ShopCase stockHost 'Projected Starter stock leaked to a locked profile.' Slot
    Test-ShopCase malformedStock 'Invalid native shop stock save.' Host
    Test-ShopCase valid '' ''
    Test-ShopCase valid '' '' -GuestOnly
    Test-ShopCase positiveIds '' Guest -GuestOnly
    Test-ShopCase valid '' Host -GuestOnly
    Test-ShopCase lateCensus 'Invalid Guest native Starter census order.' Guest -GuestOnly
    Test-ShopCase noActor 'Invalid Guest native Starter seller.' Guest -GuestOnly
    Test-ShopCase lockedActor 'Invalid Guest native Starter seller.' Host -GuestOnly
    Test-ShopCase lockedBox 'Invalid Guest native Starter inventory.' Host -GuestOnly
    foreach ($fault in 'wrongActor','badParent','noRegistration') {
        Test-ShopCase $fault 'Invalid Guest native Starter spawner.' Guest -GuestOnly
    }
    foreach ($fault in 'zeroStock','changedCount','lostBox') {
        Test-ShopCase $fault 'Invalid Guest native Starter inventory.' Guest -GuestOnly
    }
    foreach ($fault in 'duplicateBox','boughtBox') {
        Test-ShopCase $fault 'Invalid Guest native Starter box.' Guest -GuestOnly
    }
    foreach ($invalid in @(@{EmptyHostSlot=$true},@{HostCheckpoint=[guid]::NewGuid()})) {
        $trace = [Collections.Generic.List[string]]::new()
        $rejected = $false
        try { & "$tests/CheckShopRestore.ps1" -GuestOnly @invalid }
        catch [System.Management.Automation.ParameterBindingException] { $rejected = $true }
        if (!$rejected -or $trace.Count) { throw 'Guest-only wrapper admitted a host overlay.' }
    }
    Write-Host 'PASS guest-only role restrictions, Starter seller identity and native box evidence.'
    foreach ($invalid in 'noGuardGuest','wrongGuard','heldGuard','lateGuard','doubleGuard') {
        Test-ShopCase $invalid 'Invalid Guest merchant guard replay.'
    }
    Test-ShopCase nativeGuard 'Unexpected Host merchant guard replay.'
    Test-ShopCase noGuardHost 'Invalid Host merchant guard replay.' Slot
    Test-ShopCase repeat '' Slot
    Test-ShopCase repeatEarlyRoll 'Invalid Host repeat stock reroll or stash seed.' Slot
    Test-ShopCase repeatReroll 'Invalid Host repeat stock reroll or stash seed.' Slot
    Test-ShopCase repeatReseed 'Invalid Guest repeat stock reroll or stash seed.' Slot
    foreach ($fault in 'repeatScene','repeatGuard','repeatDirty','repeatStore','repeatSwap','repeatSold','repeatDuplicate') {
        Test-ShopCase $fault 'Invalid Guest' Slot
    }
    foreach ($fault in 'repeatOnce','repeatActor','repeatMissingEnd') { Test-ShopCase $fault 'Invalid Host repeat' Slot }
    foreach ($fault in 'repeatMissing','repeatWrongId','repeatStale','repeatExtra') {
        Test-ShopCase $fault 'Invalid shop repeat barrier' Slot
    }
    Test-ShopCase repeatOrders 'Invalid shop checkpoint restoration.' Slot
    Test-ShopCase unexpectedRepeat 'Unexpected Host shop repeat.' Slot
    $trace = [Collections.Generic.List[string]]::new()
    $denied = $false
    try { & "$tests/CheckShopRestore.ps1" -HostCheckpoint ([guid]::NewGuid()) -Repeat -Checkout }
    catch { if ($_.Exception.Message -cne 'Run shop repeat separately from checkout.') { throw }; $denied = $true }
    if (!$denied -or $trace.Count) { throw 'Combined checkout and repeat reached the trial guard.' }
    Write-Host 'PASS two Hub connections, matching scene and merchant, fresh seller actors and reconnect barriers.'
    Test-ShopCase sale '' Slot
    Test-ShopCase saleRepeat 'Unexpected Host Starter checkout.' Slot
    Test-ShopCase saleCount 'Invalid Starter payment sequence.' Slot
    Test-ShopCase saleMismatch 'Starter delivery disagreement.' Slot
    Test-ShopCase saleDuplicate 'Unexpected Host Starter checkout.' Slot
    Test-ShopCase valid '' Slot
    Test-ShopCase valid '' Empty
    Test-ShopCase wrongType 'Expected only the saved Starter merchant.' Slot
    Test-ShopCase extraMerchant 'Expected only the saved Starter merchant.' Slot
    Test-ShopCase receipt 'Unexpected procedural shop orders.' Slot
    Test-ShopCase noRestore 'Invalid shop checkpoint restoration.' Slot
    Test-ShopCase earlyRestore 'Invalid shop checkpoint restoration order.' Slot
    Test-ShopCase backup 'Invalid shop checkpoint restoration.' Slot
    Test-ShopCase lostSlot 'Expected only the saved Starter merchant.' Slot
    Test-ShopCase leakedSlot 'Unexpected merchant in empty host slot.' Empty
    Write-Host 'PASS independent restored and empty host slot, native isolation and primary integrity.'
    Test-ShopCase lost 'Lost native Starter rescue.' Guest
    Test-ShopCase leak 'Native Starter flag no longer absent.'
    foreach ($fault in 'stale','wrongRaw','wrongView','late','duplicate','missing') {
        Test-ShopCase $fault 'Invalid Guest shop restoration evidence.'
    }
    Write-Host 'PASS synthetic shop restore pairs, pre-launch flags and teardown evidence.'
} finally {
    foreach ($key in $prior.Keys) {
        if ($null -eq $prior[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    }
    $target = Get-Item -LiteralPath $synthetic
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $leaf -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe synthetic fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
