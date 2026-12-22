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
    param([string]$Role,[guid]$Owner,[int]$Cash,[string[]]$Items,[string[]]$Receipts,[int]$BonusXP)
    $file = Join-Path "$slot/$Role" "$($Owner.ToString('N')).account"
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
    Assert-ExtractEvidence $gun $false -Seed 37
    Assert-ExtractEvidence $gun $false -First ($container.Replace('11','12'))
    Assert-ExtractEvidence ($gun.Replace('"Fired":false','"Fired":true')) $false
    Assert-ExtractEvidence ($gun.Replace('Suppressor_Magma45','Broken')) $false
    Assert-ExtractEvidence $pistol $false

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
    Write-Host 'PASS synthetic trade balances, retained inventory and work order payouts'
} finally {
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName -ne $root.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic lab path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
