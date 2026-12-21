[CmdletBinding()]
param([Parameter(Mandatory)][guid]$PaidProfile, [switch]$CheckFacilityTasks)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$fresh = [guid]::NewGuid()
foreach ($role in 'Host','Guest') {
    $profiles = "$lab/Pair$role/profiles"
    $dest = New-Item -ItemType Directory -Path "$profiles/$fresh"
    Copy-Item -LiteralPath "$profiles/$PaidProfile/coop" -Destination $dest.FullName -Recurse
}
$slot = "$lab/PairHost/profiles/$fresh/coop/slot-1"
function Read-OrderProgress {
    $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($stream)
    try { ($reader.ReadToEnd() | ConvertFrom-Json).Data } finally { $reader.Dispose() }
}
function Read-ProfileEvidence {
    foreach ($role in 'Host','Guest') {
        $path = "$lab/Pair$role/profiles/$fresh/coop"
        Get-ChildItem -LiteralPath $path -Recurse -File |
            Where-Object { $_.Name -match '\.(account|spent)$|^run-history\.json$' } |
            Sort-Object FullName | ForEach-Object { "$($_.FullName) $((Get-FileHash -LiteralPath $_.FullName).Hash)" }
    }
}
$evidence = @(Read-ProfileEvidence)
if ($evidence.Count -ne 5) { throw 'Expected two accounts, two spending records and one history.' }
$orders = Read-OrderProgress
$old = @{}
try {
    foreach ($key in 'PAYOUT','REPEAT','FULL','CHAIN','NEXT','ALTERNATE','CARD','REWARD','WIPE','HUB_EXIT') {
        $name = "RETUBED_COOP_TRIAL_$key"
        $old[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$null)
    }
    $env:RETUBED_COOP_TRIAL_PAYOUT = 'audit'
    Write-Host "Reopening paid campaign on fresh profile $fresh"
    $start = Get-Date
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
    if (Compare-Object $evidence @(Read-ProfileEvidence) -SyncWindow 0) {
        throw 'An account, spending record or run history changed on restart.'
    }
    foreach ($role in 'Host','Guest') {
        $log = Get-ChildItem "$lab/Pair$role/logs/player_*.log" | Where-Object CreationTime -ge $start | Sort-Object CreationTime -Descending | Select-Object -First 1
        $folder = if ($role -eq 'Host') { 'host' } else { 'guests' }
        $account = @(Get-ChildItem "$slot/$folder/*.account")
        if ($account.Count -ne 1) { throw "Unexpected $role account count." }
        $r = [IO.BinaryReader]::new($account[0].OpenRead())
        try {
            $r.BaseStream.Position = 20
            $cash = $r.ReadInt32()
            $count = $r.ReadInt32()
            for ($i=0; $i -lt $count; $i++) { $null = $r.ReadBytes($r.ReadInt32()) }
            if ($r.ReadInt32() -ne 0x3152574F) { throw 'Missing ledger.' }
            $id = [guid]::new($r.ReadBytes(16)).ToString('N')
            $null = $r.ReadBytes(12)
            $xp = $r.ReadInt32()
            if ($CheckFacilityTasks) {
                $paid = $r.ReadInt32()
                if ($paid -lt 2 -or $paid -gt 100000) { throw "Unexpected $role payment count." }
                $receipts = @(for ($i=0; $i -lt $paid; $i++) {
                    $length = $r.ReadInt32()
                    if ($length -le 0 -or $length -gt 4096) { throw "Invalid $role receipt size." }
                    [Text.Encoding]::UTF8.GetString($r.ReadBytes($length))
                })
                foreach ($task in 'extref://footlong.base/wo_014_enterthefacility','extref://footlong.base/wo_017_fixmachinesextractloot') {
                    if (@($orders.CompletedWorkOrdersRefs -ceq $task).Count -ne 1 -or
                        @($receipts -ceq $task).Count -ne 1) { throw "Missing or duplicate $role task $task." }
                }
                Write-Host "PASS $role has one receipt for each completed facility task."
            }
        } finally { $r.Dispose() }
        $proof = "[Orders] Reopened ledger=$id cash=$cash stash=$count xp=$xp"
        if (!$log -or !(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $role proof $proof" }
    }
    $after = Read-OrderProgress
    if (!$orders -or !$after -or !$orders.ObjectiveProgress -or !$orders.CompletedWorkOrdersRefs) {
        throw 'Missing work order checkpoint.'
    }
    foreach ($key in $orders.PSObject.Properties.Name) {
        $beforeJson = ConvertTo-Json -InputObject $orders.$key -Depth 60 -Compress
        $afterJson = ConvertTo-Json -InputObject $after.$key -Depth 60 -Compress
        if ($beforeJson -cne $afterJson) { throw "Changed work order data in $key" }
    }
    Write-Host 'PASS fresh processes reopened both rewards, spending and prior progress without replay.'
} finally {
    foreach ($name in $old.Keys) { [Environment]::SetEnvironmentVariable($name,$old[$name]) }
}
