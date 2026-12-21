[CmdletBinding()]
param([Parameter(Mandatory)][guid]$CompletedProfile)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$session = [guid]::NewGuid()
foreach ($role in @('Host','Guest')) {
    $profiles = "$lab/Pair$role/profiles"
    $dest = New-Item -ItemType Directory -Path "$profiles/$session"
    Copy-Item -LiteralPath "$profiles/$CompletedProfile/coop" -Destination $dest.FullName -Recurse
}
$slot = "$lab/PairHost/profiles/$session/coop/slot-1"
$history = "$slot/run-history.json"
$first = @(Get-Content -LiteralPath $history -Raw | ConvertFrom-Json)
if ($first.Count -ne 1 -or $first[0].died -or $first[0].depthLevel -ne 5) { throw 'Expected one successful six-facility run.' }
function Read-Orders {
    $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($stream)
    try { ($reader.ReadToEnd() | ConvertFrom-Json).Data } finally { $reader.Dispose() }
}
function Read-Accounts {
    foreach ($role in @('host','guests')) {
        $files = @(Get-ChildItem "$slot/$role/*.account")
        if ($files.Count -ne 1) { throw "Expected one $role account." }
        $reader = [IO.BinaryReader]::new($files[0].OpenRead())
        try {
            $reader.BaseStream.Position = 20
            $balance = $reader.ReadInt32()
            if ($reader.ReadInt32() -ne 1) { throw "Expected one $role extraction." }
            $item = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($reader.ReadInt32())) | ConvertFrom-Json
            if ($item.Objects.Count -ne 1 -or $item.Objects[0].ItemDef -ne 'extref://footlong.base/MetalContainer_Small') {
                throw "Unexpected $role item."
            }
            $ledger = [Convert]::ToBase64String($reader.ReadBytes([int]($reader.BaseStream.Length-$reader.BaseStream.Position)))
            "$role $($files[0].Name) $balance $ledger"
        } finally { $reader.Dispose() }
    }
}
$accounts = @(Read-Accounts)
$orders = Read-Orders
$vars = @{ RETUBED_COOP_TRIAL_WIPE='1'; RETUBED_COOP_TRIAL_REPEAT='1'; RETUBED_COOP_TRIAL_SEED='-2000510018' }
$prior = @{}
try {
    foreach ($name in $vars.Keys) {
        $prior[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$vars[$name])
    }
    Write-Host "Second campaign profile $session"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session
    $runs = @(Get-Content -LiteralPath $history -Raw | ConvertFrom-Json)
    if ($runs.Count -ne 2 -or !$runs[1].died -or ($runs[0] | ConvertTo-Json -Compress) -cne ($first[0] | ConvertTo-Json -Compress)) {
        throw 'Previous run changed or wipe missing.'
    }
    if (Compare-Object $accounts @(Read-Accounts) -SyncWindow 0) { throw 'Wallet, owner or reward ledger changed.' }
    $after = Read-Orders
    foreach ($ref in $orders.CompletedWorkOrdersRefs) {
        if ($ref -notin $after.CompletedWorkOrdersRefs) { throw "Lost completed order $ref" }
    }
    foreach ($group in @('CoopFlags','ObjectiveProgress')) {
        foreach ($field in $orders.$group.PSObject.Properties) {
            $value = $after.$group.PSObject.Properties[$field.Name]
            if (!$value -or $value.Value -lt $field.Value) { throw "Lost $group $($field.Name)" }
        }
    }
    Write-Host 'PASS earlier extraction and new wipe, both wallets, private stashes, reward ledgers, flags and order progress.'
} finally {
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
