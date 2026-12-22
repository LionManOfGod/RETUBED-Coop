# Run an unchanged copy of the verifier against an isolated synthetic lab.
$ErrorActionPreference = 'Stop'
$build = Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
$root = [IO.Directory]::CreateDirectory($build)
$name = "trade-proof-$([guid]::NewGuid().ToString('N'))"
$fixture = New-Item -ItemType Directory -Path (Join-Path $root.FullName $name)
$run = [guid]::NewGuid()
$seller = [guid]::NewGuid()
$buyer = [guid]::NewGuid()
$tutorial = 'extref://footlong.base/wo_001_confirmdigitcount'
$entry = 'extref://footlong.base/wo_014_enterthefacility'
$container = '{"Objects":[{"ItemDef":"extref://footlong.base/MetalContainer_Small","InstanceSeed":11}]}'
$pistol = '{"Objects":[{"ItemDef":"extref://footlong.base/M1911A1","InstanceSeed":12}]}'

$base = 'extref://footlong.base/'
$round = @{ Fired=$false; ItemDef="${base}Round_45ACP_FMJ_M1911" }
$gun = @{ Objects=@(
    @{ ItemDef="${base}M1911A1"; InstanceSeed=-37; Components=@(
        @{State=@{ MagazineObjectIndex=1; Barrels=@{ Chamber=@{ Fired=$false; LoadedRound=$round.ItemDef } }
            AttachedObjects=@(@{ObjectIndex=2}) }}
    ) }
    @{ ItemDef="${base}M1911A1_7rd_Magazine"; InstanceSeed=25; Components=@(@{State=@{LoadedRounds=@($round,$round,$round)}}) }
    @{ ItemDef="${base}Suppressor_Magma45"; InstanceSeed=35 }
) } | ConvertTo-Json -Depth 12 -Compress
$ledger = [guid]::NewGuid()

function Write-TradeRecord([IO.BinaryWriter]$Writer,[string]$Record) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($Record)
    $Writer.Write($bytes.Length)
    $Writer.Write($bytes)
}

function Write-TradeAccount {
    param([string]$Role,[guid]$Owner,[int]$Cash,[string[]]$Items,[string[]]$Receipts,[int]$BonusXP,[switch]$Staged)
    $file = Join-Path "$slot/$Role" "$($Owner.ToString('N')).account"
    if ($Staged) { $file += '.extract' }
    $w = [IO.BinaryWriter]::new([IO.File]::Create($file))
    try {
        $w.Write(0x32434352) # RCC2
        $w.Write($Owner.ToByteArray())
        $w.Write($Cash)
        $w.Write($Items.Count)
        foreach ($item in $Items) { Write-TradeRecord $w $item }
        $w.Write(0x3152574F) # OWR1
        $w.Write($ledger.ToByteArray())
        foreach ($resource in 0,0,0) { $w.Write($resource) }
        $w.Write([int](25 * $Receipts.Count + $BonusXP))
        $w.Write($Receipts.Count)
        foreach ($receipt in $Receipts) { Write-TradeRecord $w $receipt }
    } finally { $w.Dispose() }
}

function New-ExtractionDecision([string]$Account,[guid]$Owner) {
    $w = [IO.BinaryWriter]::new([IO.File]::Create("$Account.deposit"))
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $w.Write(0x32504544)
        $w.Write($Owner.ToByteArray())
        foreach ($path in $Account,"$Account.extract") {
            $w.Write($sha.ComputeHash([IO.File]::ReadAllBytes($path)))
        }
    } finally { $sha.Dispose(); $w.Dispose() }
}

function Assert-TradeEvidence {
    param([string]$Reject,[int]$SellerCash=10,[int]$BuyerCash=20,
        [string[]]$SellerItems=@(),[string[]]$BuyerItems=@($container),
        [string[]]$SellerReceipts=@($tutorial,$entry),[string[]]$BuyerReceipts=@($entry),[int]$ExtraXP=0)
    Write-TradeAccount host $seller $SellerCash $SellerItems $SellerReceipts 0
    Write-TradeAccount guests $buyer $BuyerCash $BuyerItems $BuyerReceipts $ExtraXP
    try { & $verifier -Profile $run -TradePark 6>$null }
    catch {
        if (!$Reject -or $_.Exception.Message -cne "Offline check failed during $Reject.") { throw }
        return
    }
    if ($Reject) { throw "Unexpected acceptance during $Reject." }
}

try {
    $tests = [IO.Directory]::CreateDirectory("$($fixture.FullName)/tests")
    $verifier = Join-Path $tests.FullName 'VerifyRestartAccounts.ps1'
    Copy-Item -LiteralPath "$PSScriptRoot/VerifyRestartAccounts.ps1" -Destination $verifier
    $lab = "$($fixture.FullName)/build/lab"
    $authority = "$lab/PairHost/profiles/$run/coop"
    $visitor = "$lab/PairGuest/profiles/$run/coop"
    $slot = "$authority/slot-1"
    foreach ($folder in "$slot/host","$slot/guests",$visitor) {
        [void][IO.Directory]::CreateDirectory($folder)
    }
    [IO.File]::WriteAllBytes("$authority/player.id",$seller.ToByteArray())
    [IO.File]::WriteAllBytes("$visitor/player.id",$buyer.ToByteArray())
    [IO.File]::WriteAllBytes("$slot/campaign.id",[guid]::NewGuid().ToByteArray())

    Assert-TradeEvidence
    Assert-TradeEvidence -BuyerReceipts @($tutorial,$entry)
    $payment = 'trade payment and withdrawn weapon'
    $rewards = 'trade work order receipts'
    Assert-TradeEvidence $payment -SellerCash 20
    Assert-TradeEvidence $payment -BuyerCash 10
    Assert-TradeEvidence $payment -SellerItems @($pistol)
    Assert-TradeEvidence $payment -BuyerItems @()
    Assert-TradeEvidence $payment -BuyerItems @($pistol)
    Assert-TradeEvidence $payment -BuyerItems @($container,$pistol)
    # The previous buyer file must be identical apart from the one new gun record.
    $file = "$slot/guests/$($buyer.ToString('N')).account"
    Write-TradeAccount guests $buyer 20 @($container) @($entry) 0
    Copy-Item -LiteralPath $file -Destination "$file.bak"
    function Assert-ExtractEvidence([string]$Item,[bool]$Accept,[int]$Seed=-37,[string]$First=$container) {
        Write-TradeAccount guests $buyer 20 @($First,$Item) @($entry) 0
        try { & $verifier -Profile $run -TradePark -TradeExtract -TradeSeed $Seed 6>$null }
        catch {
            if ($Accept -or $_.Exception.Message -cne 'Offline check failed during extracted purchase.') { throw }
            return
        }
        if (!$Accept) { throw 'Unexpected extracted purchase acceptance.' }
    }
    Assert-ExtractEvidence $gun $true

    # A published DEP2 decision promises exactly one new stash record. Neither
    # primary nor staged files may be changed by the offline verifier.
    function Assert-PendingEvidence([string]$Reject,[int]$Seed=-37) {
        try {
            $result = @(& $verifier -Profile $run -TradePark -TradeExtract -TradeSeed $Seed -PendingExtraction 6>$null)
        } catch {
            if (!$Reject -or $_.Exception.Message -cne "Offline check failed during $Reject.") { throw }
            return
        }
        if ($Reject -or $result.Count) { throw 'Unexpected pending verification result.' }
    }
    $invalid = 'current account validation'
    $badItem = 'extracted purchase'
    Write-TradeAccount guests $buyer 20 @($container) @($entry) 0
    Assert-PendingEvidence $invalid
    Write-TradeAccount guests $buyer 20 @($container,$gun) @($entry) 0 -Staged
    Assert-PendingEvidence $invalid
    New-ExtractionDecision $file $buyer
    $manifest = @($file,"$file.extract","$file.deposit")
    $beforeHashes = @((Get-FileHash -LiteralPath $manifest).Hash)
    Assert-PendingEvidence
    foreach ($options in @(
        @{}
        @{ TradePark=$true; TradeSeed=-37 }
        @{ TradeExtract=$true; TradeSeed=-37 }
        @{ TradePark=$true; TradeExtract=$true }
        @{ TradePark=$true; TradeExtract=$true; TradeSeed=0 }
        @{ TradePark=$true; TradeExtract=$true; TradeSeed=-37; BeforeProfile=[guid]::NewGuid() }
    )) {
        try { & $verifier -Profile $run -PendingExtraction @options 6>$null }
        catch {
            if ($_.Exception.Message -cnotlike 'Use -PendingExtraction only*') { throw }
            continue
        }
        throw 'Invalid pending extraction options were accepted.'
    }
    Assert-PendingEvidence $badItem -Seed 37
    Assert-TradeEvidence $invalid
    if (Compare-Object $beforeHashes @((Get-FileHash -LiteralPath $manifest).Hash) -SyncWindow 0) {
        throw 'Verification rewrote an extraction decision or account.'
    }
    foreach ($other in "$file.deposit.new","$file.new","$file.extract.new",
        "$slot/host/$($seller.ToString('N')).account.deposit","$slot/guests/other.account.extract","$visitor/.deposit") {
        [IO.File]::WriteAllBytes($other,[byte[]]@(1))
        try { Assert-PendingEvidence $invalid }
        finally { Remove-Item -LiteralPath $other -Force }
    }
    $good = [IO.File]::ReadAllBytes("$file.deposit")
    foreach ($offset in 3,4,20,52,83) {
        $damaged = $good.Clone()
        $damaged[$offset] = $damaged[$offset] -bxor 1
        [IO.File]::WriteAllBytes("$file.deposit",$damaged)
        Assert-PendingEvidence $invalid
    }
    [IO.File]::WriteAllBytes("$file.deposit",$good[0..82])
    Assert-PendingEvidence $invalid
    [IO.File]::WriteAllBytes("$file.deposit",($good + 0))
    Assert-PendingEvidence $invalid
    [IO.File]::WriteAllBytes("$file.deposit",$good)
    [IO.File]::Delete("$file.extract")
    Assert-PendingEvidence $invalid
    foreach ($items in @(@($container,$pistol),@($container,$gun,$gun),@($container.Replace('11','12'),$gun))) {
        Write-TradeAccount guests $buyer 20 $items @($entry) 0 -Staged
        New-ExtractionDecision $file $buyer
        Assert-PendingEvidence $badItem
    }
    Write-TradeAccount guests $buyer 20 @($container,$gun) @($entry,$tutorial) 0 -Staged
    New-ExtractionDecision $file $buyer
    Assert-PendingEvidence $badItem
    Write-TradeAccount guests $buyer 19 @($container,$gun) @($entry) 0 -Staged
    New-ExtractionDecision $file $buyer
    Assert-PendingEvidence $badItem
    Write-TradeAccount guests $buyer 20 @($container,$gun) @($entry) 0 -Staged
    New-ExtractionDecision $file $buyer
    Write-TradeAccount host $seller 11 @() @($tutorial,$entry) 0
    Assert-PendingEvidence $payment
    Write-TradeAccount host $seller 10 @() @($tutorial,$entry) 0
    Assert-PendingEvidence
    [IO.File]::Delete("$file.deposit")
    [IO.File]::Delete("$file.extract")
    Assert-ExtractEvidence $gun $false -Seed 37
    Assert-ExtractEvidence $gun $false -First ($container.Replace('11','12'))
    Assert-ExtractEvidence ($gun.Replace('"Fired":false','"Fired":true')) $false
    Assert-ExtractEvidence ($gun.Replace('Suppressor_Magma45','Broken')) $false
    Assert-ExtractEvidence $pistol $false

    # Isolate every sidecar. A valid account and backup cannot prove that a
    # pending deposit is settled, even if its other staging file is absent.
    foreach ($prefix in "$slot/guests/$($buyer.ToString('N'))","$slot/host/$($seller.ToString('N'))","$visitor/$($buyer.ToString('N'))") {
        foreach ($suffix in '.account.new','.account.extract','.account.extract.new','.account.deposit',
            '.account.deposit.new','.account.deposit.tmp','.deposit','.deposit.new','.extract') {
            $stage = $prefix + $suffix
            [IO.File]::WriteAllBytes($stage,[byte[]]@(1))
            try { Assert-TradeEvidence 'current account validation' }
            finally { Remove-Item -LiteralPath $stage -Force }
        }
    }
    foreach ($suffix in '.extract','.deposit','.deposit.new') {
        $blocked = $file + $suffix
        [void][IO.Directory]::CreateDirectory($blocked)
        try { Assert-TradeEvidence 'current account validation' }
        finally { [IO.Directory]::Delete($blocked) }
    }
    Assert-ExtractEvidence $gun $true

    Assert-TradeEvidence 'current account validation' -BuyerReceipts @($entry,$entry)
    Assert-TradeEvidence $rewards -SellerReceipts @($entry)
    Assert-TradeEvidence $rewards -BuyerReceipts @($tutorial)
    Assert-TradeEvidence $rewards -BuyerReceipts @($entry,'unexpected')
    Assert-TradeEvidence $rewards -ExtraXP 25
    # HostExtraction replays nested batch accounts on startup. Even a different
    # owner's orphan batch disqualifies an otherwise clean single-host fixture.
    foreach ($owner in $seller,([guid]::NewGuid())) {
        $folder = "host/$($owner.ToString('N')).extractions"
        [void][IO.Directory]::CreateDirectory("$slot/$folder")
        $batch = [guid]::NewGuid()
        Write-TradeAccount $folder $batch 0 @($pistol) @() 0
        try { Assert-TradeEvidence 'current account validation' }
        finally { Remove-Item -LiteralPath "$slot/$folder/$($batch.ToString('N')).account" -Force }
    }
    # Isolate each candidate so the default marker cannot hide a missed fallback.
    $journal = "work-order-$([guid]::NewGuid().ToString('N')).pending"
    foreach ($directory in $slot,"$slot/host") {
        foreach ($namePart in 'work-order.pending','work-order.pending.new',$journal,"$journal.new") {
            $pending = Join-Path $directory $namePart
            [IO.File]::WriteAllBytes($pending,[byte[]]@(1))
            try { Assert-TradeEvidence $rewards }
            finally { Remove-Item -LiteralPath $pending -Force }
        }
    }
    Assert-TradeEvidence
    Write-Host 'PASS synthetic trade balances, retained inventory, pending extraction decisions and work order payouts'
} finally {
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName -ne $root.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic lab path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
