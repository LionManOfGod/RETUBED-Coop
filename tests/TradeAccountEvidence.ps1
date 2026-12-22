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
        $w.Write([guid]::NewGuid().ToByteArray())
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
    Assert-TradeEvidence 'current account validation' -BuyerReceipts @($entry,$entry)
    Assert-TradeEvidence $rewards -SellerReceipts @($entry)
    Assert-TradeEvidence $rewards -BuyerReceipts @($tutorial)
    Assert-TradeEvidence $rewards -BuyerReceipts @($entry,'unexpected')
    Assert-TradeEvidence $rewards -ExtraXP 25
    [IO.File]::WriteAllBytes("$slot/work-order.pending",[byte[]]@(1))
    Assert-TradeEvidence $rewards
    Write-Host 'PASS synthetic trade balances, retained inventory and work order payouts'
} finally {
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName -ne $root.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic lab path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
