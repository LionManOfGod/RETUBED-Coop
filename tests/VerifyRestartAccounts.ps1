# Offline only. Reads existing paired lab profiles, never invokes native recovery.
# -BeforeProfile requires identical primary accounts and identities across a restart.
# -GuardPistol checks the disposable gun-grid fixture. -SplitPurchase checks StoreRestart evidence.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][Alias('AfterProfile')][guid]$Profile,
    [guid]$BeforeProfile,
    [ValidateRange(1,99)][int]$Slot=1,
    [switch]$GuardPistol,
    [switch]$SplitPurchase,
    [switch]$TradePark,
    [ValidateRange(0,2)][int]$TutorialRecipients,
    [switch]$TradeExtract,
    [int]$TradeSeed,
    [switch]$PendingExtraction,
    [switch]$BlockedTube
)
if ($BlockedTube) {
    if ($PendingExtraction) { throw 'Ambiguous extraction stage.' }
    $PendingExtraction = $true
}
$ErrorActionPreference = 'Stop'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$compare = $PSBoundParameters.ContainsKey('BeforeProfile')
if ($PendingExtraction -and (!$TradePark -or !$TradeExtract -or !$TradeSeed -or $compare)) {
    throw 'Use -PendingExtraction only with -TradePark -TradeExtract -TradeSeed and no -BeforeProfile.'
}
if ($Profile -eq [guid]::Empty -or ($compare -and ($BeforeProfile -eq [guid]::Empty -or $BeforeProfile -eq $Profile))) {
    throw 'Supply distinct nonempty lab profile IDs.'
}
if ($SplitPurchase -and (!$compare -or $GuardPistol)) { throw 'Use -SplitPurchase with -BeforeProfile and without -GuardPistol.' }
if ($TradePark -and ($SplitPurchase -or $GuardPistol)) { throw 'Use -TradePark separately from other fixtures.' }
if ($TradeExtract -ne $PSBoundParameters.ContainsKey('TradeSeed') -or ($TradeExtract -and (!$TradePark -or !$TradeSeed))) {
    throw 'Use -TradeExtract with -TradePark and the nonzero -TradeSeed from the sale.'
}
$utf8 = [Text.UTF8Encoding]::new($false,$true)

function Read-Identity([string]$Path) {
    if ((Get-Item -LiteralPath $Path).Length -ne 16) { throw 'Invalid identity length.' }
    $id = [guid]::new([IO.File]::ReadAllBytes($Path))
    if ($id -eq [guid]::Empty) { throw 'Empty identity.' }
    $id
}

function Read-Record([IO.BinaryReader]$Reader,[int]$Limit) {
    $n = $Reader.ReadInt32()
    if ($n -lt 1 -or $n -gt $Limit -or $n -gt ($Reader.BaseStream.Length-$Reader.BaseStream.Position)) {
        throw 'Invalid record length.'
    }
    $utf8.GetString($Reader.ReadBytes($n))
}

# CampaignAccount RCC1/RCC2. Opening the real account class could commit a
# staged deposit. Decode the original snapshot directly, including the OWR1 tail.
function Read-Account([IO.FileInfo]$File,[guid]$Owner,[switch]$Staged) {
    $filename = $Owner.ToString('N') + '.account'
    if ($Staged -and $BlockedTube) {
        if ($File.Name -cnotmatch ('^tube-' + $Owner.ToString('N') + '-[A-Za-z0-9_.]{43}-[A-Za-z0-9_.]{43}\.pending$')) { throw 'Wrong held owner.' }
        $filename = $File.Name
    } elseif ($Staged) { $filename += '.extract' }
    if ($File.Length -lt 28 -or $File.Length -gt 32MB -or $File.Name -cne $filename) {
        throw 'Invalid account filename or length.'
    }
    $r = [IO.BinaryReader]::new($File.OpenRead(),$utf8)
    try {
        $magic = $r.ReadInt32()
        if ($magic -notin 0x31434352,0x32434352 -or [guid]::new($r.ReadBytes(16)) -ne $Owner) { throw 'Wrong account header.' }
        $balance = $r.ReadInt32()
        $count = $r.ReadInt32()
        if ($balance -lt 0 -or $count -lt 0 -or $count -gt 10000) { throw 'Invalid account totals.' }
        $records = @(for ($i=0; $i -lt $count; $i++) {
            $item = Read-Record $r 32MB | ConvertFrom-Json
            if ($item.Objects -isnot [array] -or !$item.Objects.Count -or
                @($item.Objects | Where-Object { !$_.ItemDef }).Count) { throw 'Invalid stash entry.' }
            $item
        })
        $paid = 0
        $totals = [int[]]::new(4)
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        if ($magic -eq 0x32434352) {
            if ($r.ReadInt32() -ne 0x3152574F -or [guid]::new($r.ReadBytes(16)) -eq [guid]::Empty) { throw 'Invalid ledger.' }
            for ($n=0; $n -lt $totals.Length; $n++) {
                $totals[$n] = $r.ReadInt32()
                if ($totals[$n] -lt 0) { throw 'Invalid reward total.' }
            }
            $paid = $r.ReadInt32()
            if ($paid -lt 0 -or $paid -gt 100000) { throw 'Invalid receipt count.' }
            for ($i=0; $i -lt $paid; $i++) {
                if (!$seen.Add((Read-Record $r 4096))) { throw 'Repeated reward receipt.' }
            }
        }
        if ($r.BaseStream.Position -ne $r.BaseStream.Length) { throw 'Trailing account data.' }
        $r.BaseStream.Position = 0
        [pscustomobject]@{
            Items=$records; Paid=$paid; Balance=$balance; Receipts=$seen
            Meat=$totals[0]; Metal=$totals[1]; Mustard=$totals[2]; XP=$totals[3]
            Hash=(Get-FileHash -InputStream $r.BaseStream -Algorithm SHA256).Hash
        }
    } finally { $r.Dispose() }
}

function Read-Pair([guid]$Id) {
    $authority = "$lab/PairHost/profiles/$Id/coop"
    $guest = "$lab/PairGuest/profiles/$Id/coop"
    $folder = "$authority/slot-$Slot"
    $pair = @{ Folder=$folder; Scope=(Read-Identity "$folder/campaign.id") }
    $owners = @{host=(Read-Identity "$authority/player.id"); guests=(Read-Identity "$guest/player.id")}
    if ($owners.host -eq $owners.guests) { throw 'Shared player identity.' }
    # Only the buyer's exact DEP2 decision and staged account may remain in pending mode.
    $allowed = @()
    $holds = @(Get-ChildItem -LiteralPath $folder -Filter 'tube-*.pending' -Force)
    if ($holds.Count -ne [int]$BlockedTube.IsPresent) { throw 'Unexpected held extraction count.' }
    if ($BlockedTube) {
        $allowed = @($holds[0].FullName)
    } elseif ($PendingExtraction) {
        $path = [IO.Path]::GetFullPath("$folder/guests/$($owners.guests.ToString('N')).account")
        $allowed = @("$path.deposit","$path.extract")
    }
    # A directory blocking a stage is unsafe too. Only a regular .account.bak is a backup.
    $depositStage = '\.(?:deposit|extract)(?:\.|$)'
    if (Get-ChildItem -LiteralPath $guest -Recurse -Force | Where-Object {
        $_.Name -like '*.account*' -or $_.Name -match $depositStage
    }) { throw 'Guest wrote an account replica.' }
    if (Get-ChildItem -LiteralPath $folder -Recurse -Force | Where-Object {
        if ($_.FullName -cin $allowed) {
            $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
        } else {
            $_.Name -match '\.account\.(?!bak$)|^trade\.pending|^stores\.bin\.new$' -or
            $_.Name -match $depositStage -or ($_.PSIsContainer -and $_.Name -like '*.account*') -or
            (!$_.PSIsContainer -and $_.Directory.Name -like '*.extractions' -and $_.Name -like '*.account')
        }
    }) { throw 'Unsettled account operation.' }
    foreach ($role in 'host','guests') {
        $files = @(Get-ChildItem -LiteralPath "$folder/$role" -File -Force -Filter '*.account')
        if ($files.Count -ne 1) { throw 'Expected one account for each player.' }
        $pair[$role] = Read-Account $files[0] $owners[$role]
    }
    if ($BlockedTube) {
        $pair.HeldPath = $holds[0].FullName
        $pair.Staged = Read-Account $holds[0] $owners.guests -Staged
        $tags = foreach ($hash in $pair.guests.Hash,$pair.Staged.Hash) {
            $bytes = [byte[]]@(for ($i = 0; $i -lt 64; $i+=2) { [Convert]::ToByte($hash.Substring($i,2),16) })
            [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('/','_').Replace('+','.')
        }
        if ($holds[0].BaseName -cne "tube-$($owners.guests.ToString('N'))-$($tags[0])-$($tags[1])") {
            throw 'Held item differs from the unchanged buyer or original saved purchase.'
        }
    } elseif ($PendingExtraction) {
        $decision = Get-Item -LiteralPath "$path.deposit" -Force
        if ($decision.Length -ne 84) { throw 'Invalid decision length.' }
        $r = [IO.BinaryReader]::new($decision.OpenRead())
        try {
            if ($r.ReadUInt32() -ne 0x32504544 -or [guid]::new($r.ReadBytes(16)) -ne $owners.guests) {
                throw 'Invalid extraction decision.'
            }
            $priorHash = [BitConverter]::ToString($r.ReadBytes(32)).Replace('-','')
            $nextHash = [BitConverter]::ToString($r.ReadBytes(32)).Replace('-','')
        } finally { $r.Dispose() }
        $staged = Read-Account (Get-Item -LiteralPath "$path.extract" -Force) $owners.guests -Staged
        if ($pair.guests.Items.Count -ne 1 -or $pair.guests.Hash -cne $priorHash -or $staged.Hash -cne $nextHash) {
            throw 'Extraction decision does not match the buyer accounts.'
        }
        $pair.Staged = $staged
    }
    $pair
}

function Assert-GuardPistol($Pair) {
    $base = 'extref://footlong.base/'
    $parts = $Pair.guests.Items[0].Objects
    if ($Pair.host.Items.Count -ne 1 -or $Pair.host.Items[0].Objects.Count -ne 1 -or
        $Pair.host.Items[0].Objects[0].ItemDef -cne "${base}MetalContainer_Small" -or
        $Pair.guests.Items.Count -ne 1) { throw 'Incorrect stash partition.' }
    Assert-LoadedPurchase $parts
}

function Assert-LoadedPurchase($parts) {
    $base = 'extref://footlong.base/'
    if ($parts.Count -ne 3 -or $parts[0].ItemDef -cne "${base}M1911A1" -or
        $parts[1].ItemDef -cne "${base}M1911A1_7rd_Magazine" -or $parts[2].ItemDef -cne "${base}Suppressor_Magma45") {
        throw 'Incorrect stash partition or weapon parts.'
    }
    $states = $parts[0].Components.State
    $rounds = @($parts[1].Components.State.LoadedRounds)
    $chamber = $states.Barrels.Chamber
    if (@($states | Where-Object { $_.MagazineObjectIndex -eq 1 }).Count -ne 1 -or
        @($states.AttachedObjects | Where-Object { $_.ObjectIndex -eq 2 }).Count -ne 1 -or
        $chamber.LoadedRound -cne "${base}Round_45ACP_FMJ_M1911" -or $chamber.Fired -ne $false -or
        $rounds.Count -ne 3 -or @($rounds | Where-Object { $_.Fired -ne $false -or $_.ItemDef -cne $chamber.LoadedRound }).Count) {
        throw 'Pistol connections or ammunition changed.'
    }
}

# CampaignStock writes the boxes first, then an STK3 delivery list. Compare
# the exact two units against the original proof and the surviving receipt.
function Read-Deliveries([string]$Path,[int]$Expected,[uint32]$Product) {
    $file = Get-Item -LiteralPath $Path
    if ($file.Length -gt 4MB) { throw 'Oversized stock file.' }
    $r = [IO.BinaryReader]::new($file.OpenRead(),$utf8)
    try {
        $header = if ($Expected) { 0x334B5453 } else { 0x314B5453 }
        if ($r.ReadInt32() -ne $header) { throw 'Incorrect delivery state.' }
        $shops = $r.ReadInt32()
        if ($shops -lt 0 -or $shops -gt 128) { throw 'Invalid shop count.' }
        for ($i=0; $i -lt $shops; $i++) {
            $key = $r.ReadString()
            $rule = $r.ReadByte()
            $boxes = $r.ReadInt32()
            if (!$key -or $key.Length -gt 512 -or $rule -notin 1,2,3 -or $boxes -lt 0 -or $boxes -gt 512) { throw 'Invalid shop.' }
            for ($j=0; $j -lt $boxes; $j++) {
                # Offer (12 bytes), pose (28 bytes), section name.
                if ($r.ReadBytes(40).Length -ne 40 -or $r.ReadString().Length -gt 256) { throw 'Invalid stock box.' }
            }
        }
        if ($Expected -and $r.ReadInt32() -ne $Expected) { throw 'Wrong number of outstanding receipts.' }
        for ($i=0; $i -lt $Expected; $i++) {
            $id = [guid]::new($r.ReadBytes(16))
            $shop = $r.ReadString()
            if (!$shop -or $shop.StartsWith('atm/') -or $r.ReadUInt32() -ne $Product -or $r.ReadBytes(28).Length -ne 28) {
                throw 'Incorrect product or receipt.'
            }
            $id
        }
        if ($r.BaseStream.Position -ne $r.BaseStream.Length) { throw 'Trailing stock data.' }
    } finally { $r.Dispose() }
}

function Assert-SplitPurchase($Before,$After) {
    # The fixture funds exactly one purchase. Restoring the four balance
    # bytes to zero in memory must reproduce the full debited account.
    $buyer = Get-ChildItem -LiteralPath "$($Before.Folder)/guests" -File -Filter '*.account'
    $backup = Get-Item -LiteralPath "$($buyer.FullName).bak"
    if ($Before.guests.Balance -ne 0 -or $backup.Length -ne $buyer.Length) { throw 'Missing split purchase debit.' }
    $funded = [IO.File]::ReadAllBytes($backup.FullName)
    if ([BitConverter]::ToInt32($funded,20) -le 0) { throw 'Missing funded balance.' }
    [Array]::Clear($funded,20,4)
    $stream = [IO.MemoryStream]::new($funded,$false)
    try {
        if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $Before.guests.Hash) {
            throw 'Checkout changed other account data.'
        }
    } finally { $stream.Dispose() }
    $proof = "$lab/purchase-$BeforeProfile"
    $replay = "$lab/purchase-$Profile"
    $commit = (Get-Content -LiteralPath "$proof/committed" -Raw).Trim()
    if ($commit -cnotmatch '^([a-f0-9]{32}) ([1-9]\d*)$') { throw 'Invalid split evidence.' }
    $remaining = [guid]::ParseExact($Matches[1],'N')
    $product = [uint32]$Matches[2]
    $taken = [guid]::ParseExact((Get-Content -LiteralPath "$proof/taken" -Raw).Trim(),'N')
    if ($taken -eq $remaining -or [guid]::Empty -in $taken,$remaining -or
        (Get-Content -LiteralPath "$replay/committed" -Raw).Trim() -cne $commit -or
        (Get-Content -LiteralPath "$replay/finished" -Raw).Trim() -cne 'seen') { throw 'Incorrect recovery proof.' }
    foreach ($name in 'observed','collected') {
        if ((Get-Content -LiteralPath "$replay/$name" -Raw).Trim() -cne "$product") { throw 'Mismatched recovered product.' }
    }
    $start = "$($Before.Folder)/stores.bin"
    $end = "$($After.Folder)/stores.bin"
    $both = @(Read-Deliveries "$start.bak" 2 $product)
    if ($taken -notin $both -or $remaining -notin $both -or (Read-Deliveries $start 1 $product) -ne $remaining -or
        (Get-FileHash -LiteralPath $start).Hash -ne (Get-FileHash -LiteralPath "$end.bak").Hash) {
        throw 'Delivery identity changed during recovery.'
    }
    Read-Deliveries $end 0 $product
}

$phase = 'current account validation'
try {
    $after = Read-Pair $Profile
    if ($compare) {
        $phase = 'prior account validation'
        $before = Read-Pair $BeforeProfile
        $phase = 'unchanged accounts and campaign scope'
        if ($before.Scope -ne $after.Scope -or $before.host.Hash -ne $after.host.Hash -or
            $before.guests.Hash -ne $after.guests.Hash) { throw 'Account or scope changed.' }
    }
    if ($TradePark) {
        $phase = 'trade payment and withdrawn weapon'
        if ($after.host.Balance -ne 10 -or $after.guests.Balance -ne 20 -or
            $after.host.Items.Count -ne 0 -or $after.guests.Items.Count -ne (1 + [int]($TradeExtract -and !$PendingExtraction)) -or
            $after.guests.Items[0].Objects.Count -ne 1 -or
            $after.guests.Items[0].Objects[0].ItemDef -cne 'extref://footlong.base/MetalContainer_Small') {
            throw 'Unexpected trade settlement or remaining inventory.'
        }
        if ($TradeExtract) {
            $phase = 'extracted purchase'
            $buyer = Get-ChildItem -LiteralPath "$($after.Folder)/guests" -File -Filter '*.account'
            if ($PendingExtraction) {
                if ($after.Staged.Items.Count -ne 2) { throw 'Expected one staged item.' }
                $parts = $after.Staged.Items[1].Objects
                $purchasePath = if ($BlockedTube) { $after.HeldPath } else { "$($buyer.FullName).extract" }
                $previousHash = $after.guests.Hash
            } else {
                $parts = $after.guests.Items[1].Objects
                $purchasePath = $buyer.FullName
                $previousHash = (Get-FileHash -LiteralPath "$purchasePath.bak").Hash
            }
            Assert-LoadedPurchase $parts
            if ($parts[0].InstanceSeed -ne $TradeSeed) { throw 'Wrong sold weapon.' }

            # Undo the single appended RCC2 record in memory. The previous file
            # must match exactly, including the original container and XP ledger.
            $bytes = [IO.File]::ReadAllBytes($purchasePath)
            $offset = 32 + [BitConverter]::ToInt32($bytes,28)
            $end = $offset + 4 + [BitConverter]::ToInt32($bytes,$offset)
            $before = [byte[]]::new($bytes.Length - ($end - $offset))
            [Array]::Copy($bytes,$before,$offset)
            [BitConverter]::GetBytes([int]1).CopyTo($before,24)
            [Array]::Copy($bytes,$end,$before,$offset,$bytes.Length-$end)
            $source = [IO.MemoryStream]::new($before,$false)
            try {
                if ((Get-FileHash -InputStream $source).Hash -cne $previousHash) {
                    throw 'Expected exactly one appended record.'
                }
            } finally { $source.Dispose() }
        }
        $phase = 'trade work order receipts'
        # RewardJournal can queue multiple payouts and fall back to the host folder.
        # A staged write also disqualifies a clean shutdown.
        foreach ($directory in $after.Folder,"$($after.Folder)/host") {
            if (Get-ChildItem -LiteralPath $directory -File -Force -Filter 'work-order*.pending*' |
                Where-Object { $_.Name -match '^work-order(?:-[0-9a-f]{32})?\.pending(?:\.new)?$' }) {
                throw 'Unsettled work order.'
            }
        }
        # The timed tutorial can finish before the buyer joins. Facility entry pays both players.
        $tutorial = 'extref://footlong.base/wo_001_confirmdigitcount'
        $entry = 'extref://footlong.base/wo_014_enterthefacility'
        foreach ($role in 'host','guests') {
            $account = $after[$role]
            $hasTutorial = $account.Receipts.Contains($tutorial)
            $badTutorial = if ($PSBoundParameters.ContainsKey('TutorialRecipients')) {
                $hasTutorial -ne ($TutorialRecipients -ge $(if ($role -eq 'host') { 1 } else { 2 }))
            } else { $role -eq 'host' -and !$hasTutorial }
            if (!$account.Receipts.Contains($entry) -or $badTutorial -or
                $account.Paid -ne (1 + [int]$hasTutorial) -or $account.XP -ne (25 * $account.Paid) -or
                $account.Meat -ne 0 -or $account.Metal -ne 0 -or $account.Mustard -ne 0) {
                Write-Verbose "Unexpected $role rewards. Tutorial=$hasTutorial entry=$($account.Receipts.Contains($entry)) receipts=$($account.Paid) xp=$($account.XP)"
                throw 'Unexpected work order rewards.'
            }
        }
    }
    if ($GuardPistol) { $phase = 'guarded pistol and host stash'; Assert-GuardPistol $after }
    if ($SplitPurchase) { $phase = 'split purchase evidence'; Assert-SplitPurchase $before $after }
} catch {
    # Do not print account contents, receipt keys, identity filenames or parser errors.
    throw "Offline check failed during $phase."
}
Write-Host "PASS isolated owners, host stash=$($after.host.Items.Count) guest stash=$($after.guests.Items.Count) reward receipts=$($after.host.Paid+$after.guests.Paid)"
if ($BlockedTube) { Write-Host 'PASS uncommitted purchase held separately, no account change or deposit decision.' }
elseif ($PendingExtraction) { Write-Host 'PASS seller 10, buyer 20, one pending loaded purchase with matching decision, container and receipts.' }
elseif ($TradeExtract) { Write-Host 'PASS seller 10, buyer 20, one original loaded purchase appended with container and receipts unchanged.' }
elseif ($TradePark) { Write-Host 'PASS seller balance 10, buyer balance 20, only the buyer container remains in storage.' }
if ($compare) { Write-Host 'PASS same campaign and byte-identical host and guest accounts after restart.' }
if ($GuardPistol) { Write-Host 'PASS only the guest has the three-part pistol with a live chamber and three magazine rounds.' }
if ($SplitPurchase) { Write-Host 'PASS two paid units, one surviving receipt and no outstanding delivery after pickup.' }
