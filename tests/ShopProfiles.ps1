# Shared Starter checkpoint, path and native save checks. Callers provide $lab, $starter and $nativeFile.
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

# Only advertise isolated release pairs that a fresh station swap can consume.
function Assert-ShopArchive([string]$LabRoot,[guid]$Session,[string]$Target) {
    $lab = [IO.Path]::GetFullPath($LabRoot)
    $index = @{Pocket=1;Fashion=2;Hoarding=3}[$Target]
    if (!$index -or $Session -eq [guid]::Empty) { throw 'Invalid merchant archive identity.' }
    $starter = "extref://footlong.base/FacilityFlag/FoundMerchant_$($index)_$($Target)Meat"
    Assert-ShopCheckpoint "$lab/PairHost/profiles/$Session/coop/slot-1/WorkOrders.json.gz" $true
    foreach ($side in 'Host','Guest') {
        $path = "$lab/Pair$side/profiles/$Session/SaveData/Profile0/footlong.base/Flags.json.gz"
        Assert-ShopPath $path
        $gzip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($path),[IO.Compression.CompressionMode]::Decompress)
        $reader = [IO.StreamReader]::new($gzip)
        try { $record = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        $flags = $record.Data.Flags
        $entries = @($flags.PSObject.Properties | Where-Object { $_.Name -match '/(FoundMerchant_|CannedMeat)' })
        if (($record.Version -isnot [int] -and $record.Version -isnot [long]) -or $record.Version -ne 0 -or
            $flags -isnot [pscustomobject] -or $entries.Count -ne [int]($side -eq 'Host') -or
            ($side -eq 'Host' -and ($entries[0].Name -cne $starter -or $entries[0].Value -ne 2 -or
                ($entries[0].Value -isnot [int] -and $entries[0].Value -isnot [long])))) {
            throw 'Invalid original native merchant flags.'
        }
    }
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
