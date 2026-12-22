# Disposable round trip without opening the game or any player's profile.
$ErrorActionPreference = 'Stop'
$export = Join-Path $PSScriptRoot '../scripts/Export-Coop.ps1'
$restore = Join-Path $PSScriptRoot '../scripts/Restore-Coop.ps1'
$lab = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('coop-roundtrip-' + [guid]::NewGuid()))).FullName
try {
    $source = "$lab/source"
    $id = [guid]::NewGuid()
    $guestId = [guid]::NewGuid()
    $scope = [guid]::NewGuid()
    $uploads = "personal/$($scope.ToString('N')).$($id.ToString('N')).uploads"
    $account = "slot-1/host/$($id.ToString('N')).account"
    [IO.Directory]::CreateDirectory("$source/coop/slot-1/host") | Out-Null
    [IO.Directory]::CreateDirectory("$source/coop/personal") | Out-Null
    [IO.File]::WriteAllBytes("$source/coop/player.id",$id.ToByteArray())
    [IO.File]::WriteAllBytes("$source/coop/slot-1/campaign.id",$scope.ToByteArray())
    [IO.File]::WriteAllBytes("$source/coop/$uploads",[byte[]](255..0))
    [IO.File]::WriteAllBytes("$source/coop/$account",[byte[]](0..255))
    # A committed guest deposit can still be waiting for primary replacement.
    # Backup and restore must preserve all three files without promoting the stage.
    $buyer = "slot-1/guests/$($guestId.ToString('N')).account"
    [void][IO.Directory]::CreateDirectory("$source/coop/slot-1/guests")
    $purchase = [Text.Encoding]::UTF8.GetBytes('{"Objects":[{"InstanceSeed":-37,"ItemDef":"extref://footlong.base/M1911A1"}]}')
    foreach ($path in $buyer,"$buyer.extract") {
        $writer = [IO.BinaryWriter]::new([IO.File]::Create("$source/coop/$path"))
        try {
            $writer.Write(0x31434352) # RCC1
            $writer.Write($guestId.ToByteArray())
            $writer.Write(20)
            $writer.Write([int]($path -ne $buyer))
            if ($path -ne $buyer) {
                $writer.Write($purchase.Length)
                $writer.Write($purchase)
            }
        } finally { $writer.Dispose() }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    $decision = [IO.BinaryWriter]::new([IO.File]::Create("$source/coop/$buyer.deposit"))
    try {
        $decision.Write(0x32504544) # DEP2
        $decision.Write($guestId.ToByteArray())
        foreach ($path in $buyer,"$buyer.extract") {
            $decision.Write($sha.ComputeHash([IO.File]::ReadAllBytes("$source/coop/$path")))
        }
    } finally { $decision.Dispose(); $sha.Dispose() }
    if ((Get-Item -LiteralPath "$source/coop/$buyer.deposit").Length -ne 84) { throw 'Invalid DEP2 fixture.' }
    [IO.File]::WriteAllText("$source/coop/slot-1/work-order.pending",'Pending payment')
    [IO.File]::WriteAllText("$source/coop/guest.ticket",'excluded')
    $zip = "$lab/private.zip"
    & $export -Lab $source -Mode Backup -Destination $zip
    $hash = (Get-FileHash -LiteralPath $zip).Hash
    $clean = "$lab/fresh lab"
    & $restore -Backup $zip -Lab $clean -ExpectedSha256 $hash
    function Confirm-RoundTrip {
        foreach ($part in @('player.id','slot-1/campaign.id',$uploads,$account,'slot-1/work-order.pending',
                $buyer,"$buyer.extract","$buyer.deposit")) {
            if ((Get-FileHash -LiteralPath "$source/coop/$part").Hash -ne
                (Get-FileHash -LiteralPath "$clean/coop/$part").Hash) { throw "Changed file $part" }
        }
        if (Test-Path -LiteralPath "$clean/coop/guest.ticket") { throw 'Restored a live ticket.' }
    }
    function Confirm-Rejection([string]$Path,[string]$Expected,[string]$Target = "$lab/rejected",[string]$Digest) {
        $reason = ''
        $options = @{}
        if ($Digest) { $options.ExpectedSha256 = $Digest }
        try { & $restore -Backup $Path -Lab $Target @options } catch { $reason = $_.Exception.Message }
        if ($reason -notlike "*$Expected*") { throw "Expected '$Expected', got '$reason'." }
        if ($Target -ne $clean -and (Test-Path -LiteralPath $Target) -and
            (Get-ChildItem -LiteralPath $Target -Force)) { throw 'Left files behind after rejection.' }
    }
    Confirm-RoundTrip
    Confirm-Rejection $zip 'already exists' $clean
    Confirm-Rejection $zip 'SHA-256' "$lab/rejected" ('0' * 64)
    foreach ($case in @(
        @('summary.txt','Unexpected root'),
        @('coop/slot-1/GUEST.TICKET.bak','Invalid backup path'),
        @('coop/../outside','Invalid backup path'),
        @('coop/PLAYER.ID','duplicate backup entry'),
        @('coop/slot-1/CON.txt','Invalid backup path')
    )) {
        $copy = "$lab/$([guid]::NewGuid()).zip"
        Copy-Item -LiteralPath $zip -Destination $copy
        $archive = [IO.Compression.ZipFile]::Open($copy,'Update')
        try { $archive.CreateEntry($case[0]) | Out-Null } finally { $archive.Dispose() }
        Confirm-Rejection $copy $case[1]
    }
    [IO.File]::WriteAllBytes("$source/coop/player.id",[byte[]]::new(16))
    & $export -Lab $source -Mode Backup -Destination "$lab/empty.zip"
    Confirm-Rejection "$lab/empty.zip" 'Empty co-op identity'
    [IO.File]::WriteAllBytes("$source/coop/player.id",$id.ToByteArray())
    Confirm-RoundTrip
    $originalPair = [guid]::NewGuid()
    $newPair = [guid]::NewGuid()
    $hostFolder = [IO.Directory]::CreateDirectory("$lab/PairHost/profiles/$originalPair")
    Copy-Item -LiteralPath "$source/coop" -Destination $hostFolder.FullName -Recurse
    $guestFolder = [IO.Directory]::CreateDirectory("$lab/PairGuest/profiles/$originalPair/coop")
    $guestUploads = "personal/$($scope.ToString('N')).$($guestId.ToString('N')).uploads"
    [IO.Directory]::CreateDirectory("$($guestFolder.FullName)/personal") | Out-Null
    [IO.File]::WriteAllBytes("$($guestFolder.FullName)/$guestUploads",[byte[]](1..128))
    [IO.File]::WriteAllBytes("$($guestFolder.FullName)/player.id",$guestId.ToByteArray())
    [IO.File]::WriteAllText("$($guestFolder.FullName)/guest.ticket.new",'private')
    & "$PSScriptRoot/RestorePair.ps1" -Lab $lab -SourceProfile $originalPair -NewProfile $newPair
    $guestCopy = "$lab/PairGuest/profiles/$newPair/coop"
    if ([guid]::new([IO.File]::ReadAllBytes("$guestCopy/player.id")) -ne $guestId -or
        @(Get-ChildItem -LiteralPath $guestCopy -Force -File -Recurse).Count -ne 2 -or
        (Get-FileHash -LiteralPath "$guestCopy/$guestUploads").Hash -ne
        (Get-FileHash -LiteralPath "$($guestFolder.FullName)/$guestUploads").Hash) { throw 'Guest identity or isolation failure.' }
    $clean = "$lab/PairHost/profiles/$newPair"
    Confirm-RoundTrip
    if (Test-Path -LiteralPath "$clean/coop/$guestUploads") { throw 'Guest VendOS uploads leaked into host backup.' }
    Write-Host 'PASS direct and paired restores preserved the pending DEP2 decision, staged purchase and original guest account.'
    Write-Host 'PASS restored campaign identity and separate host and guest VendOS uploads byte for byte.'
    Write-Host 'PASS isolated campaign restore, byte fidelity, private ticket exclusion, overwrite refusal and rejected backup cleanup.'
} finally {
    if ((Split-Path -Parent $lab) -ne [IO.Path]::GetTempPath().TrimEnd('\','/') -or
        (Split-Path -Leaf $lab) -notmatch '^coop-roundtrip-[0-9a-f-]{36}$') { throw 'Unexpected fixture path.' }
    Remove-Item -LiteralPath $lab -Recurse -Force
}
