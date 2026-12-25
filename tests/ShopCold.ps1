# Read-only parser for the original, completed checkout fixture. It intentionally
# requires the zero-balance, empty-stash disposable slot, not an arbitrary player.
function Read-ShopBoundary {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Lab,
        [Parameter(Mandatory)][guid]$Profile,
        [ValidateRange(1,2147483647)][int]$Price=420
    )
    $ErrorActionPreference='Stop'
    if ($Profile -eq [guid]::Empty) { throw 'Missing disposable profile ID.' }
    $root=[IO.Path]::GetFullPath($Lab)
    $authority=Join-Path $root "PairHost/profiles/$Profile/coop"
    $peer=Join-Path $root "PairGuest/profiles/$Profile/coop"
    $slot=Join-Path $authority 'slot-1'
    $key='extref://footlong.base/Store/Store_Starter'
    $product=[uint32]2439917064
    function Read-ProofBytes([string]$Path,[int]$Limit) {
        $file=[IO.FileInfo]::new($Path)
        $chain=[Collections.Generic.Stack[IO.DirectoryInfo]]::new()
        for($p=$file.Directory;$p;$p=$p.Parent) { $chain.Push($p) }
        while($chain.Count) {
            if ($chain.Pop().Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe trial directory.' }
        }
        if (!$file.Exists -or $file.Length -gt $Limit -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Invalid trial artifact.'
        }
        return ,([IO.File]::ReadAllBytes($file.FullName))
    }
    function Read-EmptyAccount([string]$Path,[guid]$Owner,[int]$Expected) {
        $bytes=Read-ProofBytes $Path 28
        $reader=[IO.BinaryReader]::new([IO.MemoryStream]::new($bytes))
        try {
            if ($reader.ReadUInt32() -ne 0x31434352 -or [guid]::new($reader.ReadBytes(16)) -ne $Owner -or
                $reader.ReadInt32() -ne $Expected -or $reader.ReadInt32() -ne 0) { throw 'Wrong account.' }
        } finally { $reader.Dispose() }
    }
    function Read-Placement([IO.BinaryReader]$reader) {
        $norm=0.0
        for($k=0;$k -lt 7;$k++) {
            $f=[double]$reader.ReadSingle()
            if ([double]::IsNaN($f) -or [Math]::Abs($f) -gt 10000) { throw 'Invalid position.' }
            if ($k -gt 2) { $norm += $f*$f }
        }
        if ($norm -lt .99 -or $norm -gt 1.01) { throw 'Invalid orientation.' }
    }
    try {
        $leader=[guid]::new((Read-ProofBytes "$authority/player.id" 16))
        $buyer=[guid]::new((Read-ProofBytes "$peer/player.id" 16))
        if ($leader -eq $buyer -or $leader -eq [guid]::Empty -or $buyer -eq [guid]::Empty) { throw 'Owners.' }
        Read-EmptyAccount "$slot/host/$($leader.ToString('N')).account" $leader 0
        $wallet="$slot/guests/$($buyer.ToString('N')).account"
        Read-EmptyAccount $wallet $buyer 0
        Read-EmptyAccount "$wallet.bak" $buyer $Price
        $clean=Read-ProofBytes "$slot/stores.bin" 4MB
        $paid=Read-ProofBytes "$slot/stores.bin.bak" 4MB
        if ($paid.Length -le $clean.Length -or [BitConverter]::ToUInt32($clean,0) -ne 0x314B5453 -or
            [Convert]::ToBase64String($paid,4,$clean.Length-4) -cne [Convert]::ToBase64String($clean,4,$clean.Length-4)) {
            throw 'Different shelf data.'
        }
        $r=[IO.BinaryReader]::new([IO.MemoryStream]::new($paid),[Text.UTF8Encoding]::new($false,$true))
        try {
            if ($r.ReadUInt32() -ne 0x334B5453 -or $r.ReadInt32() -ne 1 -or $r.ReadString() -cne $key -or
                $r.ReadByte() -ne 1) { throw 'Missing Starter AfterLevel stock.' }
            $count=$r.ReadInt32()
            if ($count -lt 1 -or $count -gt 512) { throw 'Unexpected shelf count.' }
            for($i=0;$i -lt $count;$i++) {
                $id=$r.ReadUInt32()
                $n=$r.ReadInt32()
                if (!$id -or $id -eq $product -or $n -lt 1 -or $n -gt 100 -or $r.ReadInt32() -lt 0) {
                    throw 'Invalid remaining offer.'
                }
                Read-Placement $r
                if ($r.ReadString().Length -gt 256) { throw 'Invalid shelf section.' }
            }
            if ($r.BaseStream.Position -ne $clean.Length -or $r.ReadInt32() -ne 1) { throw 'Missing single receipt.' }
            $receipt=[guid]::new($r.ReadBytes(16))
            if ($receipt -eq [guid]::Empty -or $r.ReadString() -cne $key -or $r.ReadUInt32() -ne $product) {
                throw 'Invalid Starter delivery.'
            }
            Read-Placement $r
            if ($r.BaseStream.Position -ne $r.BaseStream.Length) { throw 'Trailing data.' }
        } finally { $r.Dispose() }
    } catch { throw 'Unexpected saved Starter purchase boundary.' }
    # Consume in memory only. Never print the returned receipt in a public report.
    [pscustomobject]@{ Receipt=$receipt; Product=$product; Remaining=$count; Price=$Price }
}

# Hash both complete profile trees, including native state and the excluded room ticket.
# Walk one directory at a time so a junction cannot lead the enumeration outside the lab.
function Get-ColdManifest([guid]$Profile) {
    if ($Profile -eq [guid]::Empty) { throw 'Invalid shop archive ID.' }
    $items = [Collections.Generic.List[string]]::new()
    foreach ($role in 'Host','Guest') {
        $root = [IO.Path]::GetFullPath("$lab/Pair$role/profiles/$Profile")
        Assert-ShopPath $root
        $dirs = [Collections.Generic.Stack[string]]::new()
        $dirs.Push($root)
        while ($dirs.Count) {
            foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($dirs.Pop())) {
                $attributes = [IO.File]::GetAttributes($path)
                if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe shop archive link.' }
                $relative = $role + '/' + $path.Substring($root.Length+1).Replace('\','/')
                if ($attributes -band [IO.FileAttributes]::Directory) {
                    $items.Add("dir $relative")
                    $dirs.Push($path)
                } else {
                    $stream = [IO.File]::OpenRead($path)
                    try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                    finally { $stream.Dispose() }
                    $items.Add("$hash $relative")
                }
            }
        }
    }
    $items.Sort([StringComparer]::Ordinal)
    $items.ToArray()
}

function Assert-ColdSource([guid]$Profile,[string[]]$Original) {
    if (!$Original.Count -or (Compare-Object $Original @(Get-ColdManifest $Profile) -CaseSensitive)) {
        throw 'Source shop archive changed.'
    }
}

function Get-ColdBoundary([guid]$Profile) {
    foreach ($role in 'Host','Guest') { Assert-ShopDisk "$lab/Pair$role/profiles/$Profile" $false }
    $slot = "$lab/PairHost/profiles/$Profile/coop/slot-1"
    Assert-ShopCheckpoint "$slot/WorkOrders.json.gz" $true
    $paid = Read-ShopBoundary -Lab $lab -Profile $Profile
    if ($paid.Remaining -ne 16) { throw 'Expected sixteen unsold Starter boxes.' }
    $paid
}

function New-ColdReplay([guid]$Source,[guid]$Id,[string[]]$Original) {
    if ($Source -eq $Id -or $Id -eq [guid]::Empty) { throw 'Require a fresh shop replay ID.' }
    $proof = [IO.Path]::GetFullPath("$lab/purchase-$Id")
    foreach ($role in 'Host','Guest') {
        Assert-ShopPath "$lab/Pair$role/profiles"
        if (Test-Path -LiteralPath "$lab/Pair$role/profiles/$Id") { throw 'Existing shop replay profile.' }
    }
    if (Test-Path -LiteralPath $proof) { throw 'Existing shop replay evidence.' }
    Assert-ColdSource $Source $Original
    $paid = Get-ColdBoundary $Source
    & "$PSScriptRoot/VerifyRestartAccounts.ps1" -Profile $Source | Out-Host
    & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $Source -NewProfile $Id -Lab $lab | Out-Host
    Assert-ColdSource $Source $Original
    $restored = @(Get-ColdManifest $Id)
    $expected = @($Original -cmatch '^[A-F0-9]{64} (Guest|Host)/coop/' -cnotmatch '/guest\.ticket')
    $actual = @($restored -cnotmatch '^dir ')
    if (!$expected.Count -or (Compare-Object $expected $actual -CaseSensitive)) { throw 'Unexpected shop restore files.' }
    $root = "$lab/PairHost/profiles/$Id/coop/slot-1"
    Assert-ShopCheckpoint "$root/WorkOrders.json.gz" $true
    $copy = Read-ShopBoundary -Lab $lab -Profile $Id
    if ($copy.Receipt -ne $paid.Receipt -or $copy.Remaining -ne $paid.Remaining) { throw 'Wrong Starter receipt.' }
    & "$PSScriptRoot/VerifyRestartAccounts.ps1" -Profile $Id -BeforeProfile $Source | Out-Host
    $file = [IO.Path]::GetFullPath("$root/stores.bin")
    $target = (Get-FileHash -LiteralPath "$file.bak").Hash
    $clean = (Get-FileHash -LiteralPath $file).Hash
    [IO.File]::Copy("$file.bak","$file.replay",$false)
    [IO.File]::Replace("$file.replay",$file,"$lab/PairHost/profiles/$Id/stores.rollback")
    if ((Get-FileHash -LiteralPath $file).Hash -cne $target -or
        (Get-FileHash -LiteralPath "$lab/PairHost/profiles/$Id/stores.rollback").Hash -cne $clean) { throw 'Wrong replay stock transition.' }
    $null = New-Item -ItemType Directory -Path $proof -ErrorAction Stop
    Assert-ShopPath $proof
    $commit = $paid.Receipt.ToString('N') + ' ' + $paid.Product
    $bytes = [Text.Encoding]::ASCII.GetBytes($commit)
    $stream = [IO.File]::Open("$proof/committed",'CreateNew','Write','None')
    try { $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }
    [pscustomobject]@{ Folder=$proof; Id=$Id; Source=$Source; Commit=$commit; Stock=$clean; Paid=$target }
}

function Read-ColdGrip($Replay) {
    $file = "$($Replay.Folder)/gripped"
    Assert-ShopPath $Replay.Folder
    Assert-ShopPath $file
    $held = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file))
    if ($held -cnotmatch '^id=([1-9][0-9]{0,9}) epoch=([1-9][0-9]{0,9}) host=([1-9][0-9]{0,19}) receipt=([a-f0-9]{32})\z') {
        throw 'Invalid Starter grip marker.'
    }
    [uint32]$item = 0
    [uint32]$epoch = 0
    [uint64]$holder = 0
    $receipt = $Replay.Commit.Split(' ')[0]
    if (![uint32]::TryParse($Matches[1],[ref]$item) -or ![uint32]::TryParse($Matches[2],[ref]$epoch) -or
        $epoch -eq [uint32]::MaxValue -or ![uint64]::TryParse($Matches[3],[ref]$holder) -or $Matches[4] -cne $receipt) {
        throw 'Invalid Starter grip identity.'
    }
    @{ Held=$held; Loose="id=$item epoch=$($epoch+1) host=$holder receipt=$receipt" }
}

function Assert-ColdMarkers($Replay,[datetime]$Started) {
    $grip = Read-ColdGrip $Replay
    $proof = $Replay.Folder
    Assert-ShopPath $proof
    $expected = [ordered]@{committed=$Replay.Commit; observed='2439917064'; gripped=$grip.Held; collected='2439917064'; finished='seen'}
    $until = [datetime]::UtcNow
    if (@(Get-ChildItem -LiteralPath $proof -Force).Count -ne $expected.Count) { throw 'Unexpected shop replay evidence.' }
    foreach ($name in $expected.Keys) {
        $file = "$proof/$name"
        Assert-ShopPath $file
        $stamp = [IO.File]::GetLastWriteTimeUtc($file)
        if (($name -eq 'committed' -and $stamp -gt $Started) -or
            ($name -ne 'committed' -and $stamp -lt $Started) -or $stamp -gt $until -or
            [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file)) -cne $expected[$name]) {
            throw 'Stale or mismatched shop replay marker.'
        }
        if ($name -ne 'committed') { $Started = $stamp }
    }
}

function Assert-ColdResult($Replay,[datetime]$Started) {
    Assert-ColdMarkers $Replay $Started
    $null = Get-ColdManifest $Replay.Id
    $paid = Get-ColdBoundary $Replay.Id
    $file = "$lab/PairHost/profiles/$($Replay.Id)/coop/slot-1/stores.bin"
    if ($paid.Receipt.ToString('N') + ' ' + $paid.Product -cne $Replay.Commit -or
        (Get-FileHash -LiteralPath $file).Hash -cne $Replay.Stock -or
        (Get-FileHash -LiteralPath "$file.bak").Hash -cne $Replay.Paid -or
        (Test-Path -LiteralPath "$file.new")) { throw 'Pending delivery or changed Starter stock.' }
    & "$PSScriptRoot/VerifyRestartAccounts.ps1" -Profile $Replay.Id -BeforeProfile $Replay.Source
}

function Assert-ColdLog([string]$Role,[string[]]$Lines,[string]$Profile,$Replay) {
    $grip = Read-ColdGrip $Replay
    $events = @($Lines -cmatch '^\[(ShopGrip|ShopCold|ShopSale|Store)\]|^\[ShopRestore\] PASS connected |^STORE: .*Coop stock template|\[Store\] PASS purchase restart ')
    $expected = @(
        if ($Role -eq 'Host') {
            '[Store] Restored uncollected product=2439917064'
            "[ShopGrip] ready $($grip.Held)"
            $stage = [IO.Path]::GetFullPath("$Profile/coop/slot-1/stores.bin.new")
            if ($events.Count -lt 3 -or !$events[2].StartsWith('[Store] Pickup delayed until the slot is writable. ') -or
                $events[2].IndexOf($stage,[StringComparison]::OrdinalIgnoreCase) -lt 0) {
                throw 'Missing locked pickup evidence on the restored host.'
            }
            $events[2]
            '[Store] PASS host pickup blocked while save locked.'
            "[ShopGrip] retry $($grip.Held)"
            "[ShopGrip] right $($grip.Held)"
            "[ShopGrip] loose $($grip.Loose)"
            '[Store] PASS restored public product=2439917064 collected once.'
            '[ShopCold] PASS host product=2439917064 count=1 remaining=16 reopens=2 receipts=0'
        } else {
            "[ShopGrip] ready $($grip.Held)"
            "[ShopGrip] right $($grip.Held)"
            "[ShopGrip] loose $($grip.Loose)"
            '[ShopCold] PASS guest product=2439917064 count=1 balance=0'
        }
        '[Info   :Multiplayer by LionManOfGod] [Store] PASS purchase restart read'
        "[ShopRestore] PASS connected role=$Role local=absent visible=True"
    )
    if (($events -join "`n") -cne ($expected -join "`n")) { throw "Invalid $Role cold Starter replay." }
}
