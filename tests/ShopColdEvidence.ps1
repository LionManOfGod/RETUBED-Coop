# Offline only. Restore generated data and exercise failed launch via a stub.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$build = [IO.Directory]::CreateDirectory("$repo/build")
$leaf = 'shop-cold-' + [guid]::NewGuid().ToString('N')
$fake = (New-Item -Type Directory -Path (Join-Path $build.FullName $leaf)).FullName
$work = [IO.Path]::GetFullPath("$fake/ModDev/Coop")
$tests = [IO.Path]::GetFullPath("$work/tests")
$lab = [IO.Path]::GetFullPath("$work/build/lab")
$prior = @{}
try {
    $null = [IO.Directory]::CreateDirectory($tests)
    $null = [IO.Directory]::CreateDirectory("$work/scripts")
    foreach ($script in 'ShopCold','ShopProfiles','CheckShopRestore','VerifyRestartAccounts','RestorePair','SoloGuard') {
        Copy-Item -LiteralPath "$PSScriptRoot/$script.ps1" -Destination $tests
    }
    Copy-Item -LiteralPath "$repo/scripts/Restore-Coop.ps1","$repo/scripts/Export-Coop.ps1" -Destination "$work/scripts"
    foreach ($name in 'RETUBED_ROOT','USERPROFILE','RECOMPLAUNCHER_DATA','TEMP','TMP','TMPDIR',
        'RETUBED_COOP_TRIAL_STORE','RETUBED_COOP_PURCHASE_LAB') {
        $prior[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$fake)
    }
    $errors=$null
    $a=[Management.Automation.Language.Parser]::ParseFile("$tests/CheckShopRestore.ps1",[ref]$null,[ref]$errors)
    if ($errors) { throw $errors[0] }
    $a.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false) | ForEach-Object { . ([scriptblock]::Create($_.Extent.Text)) }
    . "$tests/ShopProfiles.ps1"
    . "$tests/ShopCold.ps1"
    $starter='extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
    $nativeFile='SaveData/Profile0/footlong.base/Flags.json.gz'
    function Refuse([scriptblock]$Case,[string]$Expected) {
        try { & $Case } catch { if ($_.Exception.Message -match $Expected) { return }; throw }
        throw "Unexpected acceptance for $Expected"
    }
    function Write-JsonZip($Name,$Data) {
        $zip=[IO.Compression.GZipStream]::new([IO.File]::Create($Name),[IO.Compression.CompressionMode]::Compress)
        $writer=[IO.StreamWriter]::new($zip)
        try { $writer.Write((@{Version=0;Data=$Data} | ConvertTo-Json -Depth 5)) } finally { $writer.Dispose() }
    }
    function Write-Local($Id) {
        foreach($role in 'Host','Guest') {
            $folder = "$lab/Pair$role/profiles/$Id/SaveData/Profile0/footlong.base"
            $null=New-Item -Type Directory -Path $folder
            Write-JsonZip "$folder/Flags.json.gz" @{ Flags=@{} }
            Write-JsonZip "$folder/Stores.json.gz" @{ storeStates=@{} }
        }
    }
    function Write-Wallet($Name,$Owner,[int]$Price) {
        $w=[IO.BinaryWriter]::new([IO.File]::Create($Name))
        try { $w.Write(0x31434352); $w.Write($Owner.ToByteArray()); $w.Write($Price); $w.Write(0) } finally { $w.Dispose() }
    }
    function Write-Stock($Name,$Paid) {
        $w=[IO.BinaryWriter]::new([IO.File]::Create($Name))
        $shop = 'extref://footlong.base/Store/Store_Starter'
        try {
            $w.Write([int]$(if ($Paid){0x334B5453}else{0x314B5453})); $w.Write(1); $w.Write($shop); $w.Write([byte]1); $w.Write(16)
            for ($i=1;$i -le 16;$i++) {
                $w.Write($i);$w.Write(1);$w.Write(2)
                1..6 | ForEach-Object { $w.Write([float]0) }
                $w.Write([float]1); $w.Write('section')
            }
            if ($Paid) {
                $w.Write(1);$w.Write($receipt.ToByteArray());$w.Write($shop);$w.Write([uint32]2439917064)
                1..6 | ForEach-Object { $w.Write([float]0) }
                $w.Write([float]1)
            }
        } finally { $w.Dispose() }
    }
    $source=[guid]::NewGuid()
    $fresh=[guid]::NewGuid()
    $leader=[guid]::NewGuid()
    $buyer=[guid]::NewGuid()
    $receipt=[guid]::NewGuid()
    Write-Local $source
    $coop="$lab/PairHost/profiles/$source/coop"
    $guest="$lab/PairGuest/profiles/$source/coop"
    $slot="$coop/slot-1"
    $null=New-Item -ItemType Directory -Path "$slot/host","$slot/guests",$guest
    [IO.File]::WriteAllBytes("$coop/player.id",$leader.ToByteArray())
    [IO.File]::WriteAllBytes("$guest/player.id",$buyer.ToByteArray())
    [IO.File]::WriteAllBytes("$slot/campaign.id",[guid]::NewGuid().ToByteArray())
    [IO.File]::WriteAllText("$guest/guest.ticket.hub",'synthetic')
    Write-JsonZip "$slot/WorkOrders.json.gz" @{CoopFlags=@{$starter=2};ObjectiveProgress=@{};RunningWorkOrdersRefs=@();TransientWorkOrdersProcTemplate=@();CoopReceipts=@();CoopRolls=@()}
    Write-Wallet "$slot/host/$($leader.ToString('N')).account" $leader 0
    $account="$slot/guests/$($buyer.ToString('N')).account"
    Write-Wallet $account $buyer 0
    Write-Wallet "$account.bak" $buyer 420
    Write-Stock "$slot/stores.bin" $false
    Write-Stock "$slot/stores.bin.bak" $true
    $manifest=@(Get-ColdManifest $source)
    Refuse { New-ColdReplay $source $source $manifest } 'fresh'
    $replay=New-ColdReplay $source $fresh $manifest
    Refuse { New-ColdReplay $source $fresh $manifest } 'Existing'
    $start=[datetime]::UtcNow
    Write-Local $fresh
    $profile=[IO.Path]::GetFullPath("$lab/PairHost/profiles/$fresh")
    $stock="$profile/coop/slot-1/stores.bin"
    [IO.File]::Copy("$slot/stores.bin","$stock.new")
    [IO.File]::Replace("$stock.new",$stock,"$stock.bak")
    $held="id=25 epoch=7 host=112233 receipt=$($replay.Commit.Split(' ')[0])"
    $loose=$held.Replace('epoch=7','epoch=8')
    foreach ($n in 'observed','gripped','collected','finished') {
        [IO.File]::WriteAllText("$($replay.Folder)/$n",$(if($n -eq 'finished'){'seen'}elseif($n -eq 'gripped'){$held}else{'2439917064'}))
    }
    Assert-ColdResult $replay $start
    $common='[Info   :Multiplayer by LionManOfGod] [Store] PASS purchase restart read'
    $hostLog=@('[Store] Restored uncollected product=2439917064',
        "[ShopGrip] ready $held",
        "[Store] Pickup delayed until the slot is writable. Sharing violation on path $([IO.Path]::GetFullPath("$stock.new"))",
        '[Store] PASS host pickup blocked while save locked.',
        "[ShopGrip] retry $held","[ShopGrip] right $held","[ShopGrip] loose $loose",
        '[Store] PASS restored public product=2439917064 collected once.',
        '[ShopCold] PASS host product=2439917064 count=1 remaining=16 reopens=2 receipts=0',
        $common,'[ShopRestore] PASS connected role=Host local=absent visible=True')
    $guestLog=@("[ShopGrip] ready $held","[ShopGrip] right $held","[ShopGrip] loose $loose",
        '[ShopCold] PASS guest product=2439917064 count=1 balance=0',$common,'[ShopRestore] PASS connected role=Guest local=absent visible=True')
    Assert-ColdLog Host $hostLog $profile $replay
    Assert-ColdLog Guest $guestLog $profile $replay
    Refuse { Assert-ColdLog Host $hostLog "$profile-other" $replay } 'locked'
    Refuse { Assert-ColdLog Host ($hostLog + '[Store] PASS checkout') $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Guest $hostLog $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Host ($hostLog + 'STORE: placed item M1911A1 on shelf Coop stock template') $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Guest ($guestLog -cne "[ShopGrip] right $held") $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Guest ($guestLog + "[ShopGrip] right $held") $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Guest ($guestLog -replace 'id=25','id=26') $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Guest ($guestLog -replace 'host=112233','host=9988') $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Host ($hostLog -replace 'retry id=25 epoch=7','retry id=25 epoch=8') $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Host ($hostLog -replace 'epoch=8','epoch=7') $profile $replay } 'Invalid'
    Refuse { Assert-ColdLog Guest ($guestLog -replace 'epoch=8','epoch=9') $profile $replay } 'Invalid'
    $file="$($replay.Folder)/gripped"
    $time=[IO.File]::GetLastWriteTimeUtc($file)
    foreach ($bad in ($held -replace 'receipt=.*',('receipt='+[guid]::Empty.ToString('N'))),
        $held.Replace('epoch=7','epoch=4294967295'),$held.Replace('id=25','id=0'),$held.Replace('host=112233','host=18446744073709551616')) {
        [IO.File]::WriteAllText($file,$bad)
        Refuse { Assert-ColdMarkers $replay $start } 'Invalid Starter grip'
    }
    [IO.File]::WriteAllText($file,$held)
    [IO.File]::SetLastWriteTimeUtc($file,$start.AddSeconds(-1))
    Refuse { Assert-ColdMarkers $replay $start } 'marker'
    [IO.File]::SetLastWriteTimeUtc($file,$time)
    Assert-ColdMarkers $replay $start
    [IO.File]::WriteAllText("$($replay.Folder)/observed",'wrong')
    Refuse { Assert-ColdMarkers $replay $start } 'marker'
    # A failed launch must preserve the error unless it also damaged the source.
    [IO.File]::WriteAllBytes("$work/build/RetubedCoop.dll",[byte[]]@(1))
    $stub = @'
param([switch]$Pair,[switch]$Campaign,[guid]$Session)
if (!$Pair -or !$Campaign -or $Session -eq [guid]::Empty -or $Session -eq $ReplayCheckout -or
    $env:RETUBED_COOP_TRIAL_STORE -ne '0' -or $env:RETUBED_COOP_TRIAL_PURCHASE -cne 'read' -or
    $env:RETUBED_COOP_TRIAL_HUB_SHOPS -cne $Session.ToString('D') -or
    $env:RETUBED_COOP_TRIAL_SHOP_COLD -cne $Session.ToString('D') -or
    $env:RETUBED_COOP_TRIAL_SHOP_RESCUED -cne 'slot' -or
    $env:RETUBED_COOP_TRIAL_HOST_STOCK -ne '1' -or
    $env:RETUBED_COOP_PURCHASE_LAB -ne [IO.Path]::GetFullPath("$lab/purchase-$Session")) {
    throw 'Invalid replay arguments.'
}
if ($damageSource) {
    [IO.File]::WriteAllText("$lab/PairGuest/profiles/$ReplayCheckout/coop/guest.ticket.hub",'modified')
}
throw 'Synthetic replay stopped.'
'@
    Set-Content -LiteralPath "$work/scripts/Start-Hub.ps1" -Value $stub
    $damageSource = $false
    Refuse { & "$tests/CheckShopRestore.ps1" -ReplayCheckout $source } '^Synthetic replay stopped\.$'
    Assert-ColdSource $source $manifest
    $damageSource = $true
    Refuse { & "$tests/CheckShopRestore.ps1" -ReplayCheckout $source } '^Source shop archive changed\.$'
    Refuse { Assert-ColdSource $source $manifest } 'changed'
    if ($env:RETUBED_COOP_TRIAL_STORE -ne $fake -or $env:RETUBED_COOP_PURCHASE_LAB -ne $fake) {
        throw 'Leaked trial environment.'
    }
    Write-Wallet "$account.bak" $buyer 419
    Refuse { Get-ColdBoundary $source } 'boundary'
    Write-Host 'PASS synthetic cold Starter replay, failed launch and tamper guards.'
} finally {
    foreach ($name in $prior.Keys) {
        if ($null -eq $prior[$name]) { [Environment]::SetEnvironmentVariable($name,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
    }
    $target = Get-Item -LiteralPath $fake
    if ($target.Parent.FullName -ne $build.FullName -or $target.Name -ne $leaf -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe synthetic fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
