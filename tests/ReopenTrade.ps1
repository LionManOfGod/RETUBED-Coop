# Reopen the extracted purchase in two consecutive fresh pairs, never in the source profile.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$Profile, [Parameter(Mandatory)][int]$TradeSeed, [switch]$PendingExtraction)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = Join-Path $project 'build/lab'
$checks = @{ TradePark=$true; TradeExtract=$true; TradeSeed=$TradeSeed }
$verifier = Join-Path $PSScriptRoot 'VerifyRestartAccounts.ps1'
if ($PendingExtraction) { & $verifier -Profile $Profile @checks -PendingExtraction }
else { & $verifier -Profile $Profile @checks }

# Read the expected log messages from the already validated source RCC2 accounts.
# Each process must report its own ledger, including the buyer's actual tutorial XP.
function Read-ExpectedAudit([string]$Folder,[switch]$Staged) {
    $account = Get-ChildItem -LiteralPath $Folder -File -Filter '*.account' -Force
    if ($Staged) { $account = Get-Item -LiteralPath "$($account.FullName).extract" -Force }
    $reader = [IO.BinaryReader]::new($account.OpenRead())
    try {
        $reader.BaseStream.Position = 20
        $cash = $reader.ReadInt32()
        $count = $reader.ReadInt32()
        for ($i=0; $i -lt $count; $i++) {
            $length = $reader.ReadInt32()
            $reader.BaseStream.Position += $length
        }
        if ($reader.ReadInt32() -ne 0x3152574F) { throw 'Missing trade reward ledger.' }
        $ledger = [guid]::new($reader.ReadBytes(16)).ToString('N')
        $reader.BaseStream.Position += 12
        $xp = $reader.ReadInt32()
        "[Orders] Reopened ledger=$ledger cash=$cash stash=$count xp=$xp"
    } finally { $reader.Dispose() }
}

# Compare the expected primary and backup bytes across promotion. The ordinary
# verifier separately checks owner headers, ledger, item details and staging.
function Get-TradeRecoveryProof([guid]$Id,[switch]$Staged) {
    $authority = "$lab/PairHost/profiles/$Id/coop"
    $slotPath = "$authority/slot-1"
    $seller = Get-ChildItem -LiteralPath "$slotPath/host" -File -Filter '*.account' -Force
    $buyer = Get-ChildItem -LiteralPath "$slotPath/guests" -File -Filter '*.account' -Force
    $primary = $buyer.FullName
    $backup = "$primary.bak"
    if ($Staged) {
        $backup = $primary
        $primary = "$primary.extract"
    } elseif ((Test-Path -LiteralPath "$primary.deposit") -or (Test-Path -LiteralPath "$primary.extract")) {
        throw 'Extraction decision was not cleared.'
    }
    foreach ($file in "$authority/player.id","$lab/PairGuest/profiles/$Id/coop/player.id",
            "$slotPath/campaign.id",$seller.FullName,$primary,$backup) {
        (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    }
}

function Assert-TradeRecovery([guid]$Id,[string[]]$Proof,[switch]$Staged) {
    $actual = @(Get-TradeRecoveryProof $Id -Staged:$Staged)
    if (Compare-Object $Proof $actual -CaseSensitive -SyncWindow 0) {
        throw 'Trade recovery changed identity, scope, seller, buyer or pre-extraction backup.'
    }
}

function Assert-AuditLog([string]$Role,[guid]$Session,[datetime]$Since,[string]$Expected) {
    $pair = Join-Path $lab "Pair$Role"
    $logs = @(Get-ChildItem -LiteralPath "$pair/logs" -File -Filter 'player_*.log' |
        Where-Object { $_.CreationTimeUtc -ge $Since })
    if ($logs.Count -ne 1) { throw "Expected one new $Role process." }
    $log = $logs[0]
    $lines = @(Get-Content -LiteralPath $log.FullName)
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    $folder = Join-Path $pair "profiles\$Session"
    if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $folder") {
        throw "Wrong $Role reopen profile."
    }
    $summary = @(Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3)
    if ($summary.Count -ne 3 -or (Split-Path -Leaf $summary[0]) -cne $log.Name -or
        $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        @($lines -cmatch '^\[PortTest\] gap coverage final: ').Count -ne 1 -or
        $lines -match '^\[(?:Error|Fatal)\s*:RETUBED Co-op\]|^\w[\w.]*Exception:|^\[Campaign\] Generated seed=') {
        throw "Unexpected gameplay or unclean $Role shutdown."
    }
    $events = @($lines -cmatch '\[Orders\] (?:Reopened ledger=|PASS payout restart )' -creplace '^\[Info\s+:RETUBED Co-op\] ','')
    if ($events.Count -ne 2 -or $events[0] -cne $Expected -or $events[1] -cne '[Orders] PASS payout restart audit') {
        throw "Wrong $Role ledger, balance, stash, XP or audit sequence."
    }
}

$slot = "$lab/PairHost/profiles/$Profile/coop/slot-1"
$expected = @{ Host=(Read-ExpectedAudit "$slot/host"); Guest=(Read-ExpectedAudit "$slot/guests" -Staged:$PendingExtraction) }
if ($PendingExtraction) { $proof = @(Get-TradeRecoveryProof $Profile -Staged) }
$settings = @{ RETUBED_COOP_TRADE_INTERRUPT=$null; RETUBED_COOP_TRIAL_PAYOUT='audit'; RETUBED_COOP_TRIAL_TRADE_AUDIT='1' }
foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
    if (!$settings.ContainsKey($entry.Name)) { $settings[$entry.Name] = $null }
}
$previous = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$settings[$key])
    }
    $source = $Profile
    foreach ($pass in 1,2) {
        $fresh = [guid]::NewGuid()
        # RestorePair checks both manifests, including .account.bak, excluding room tickets.
        & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $source -NewProfile $fresh
        $recover = $PendingExtraction -and $pass -eq 1
        if ($recover) {
            & $verifier -Profile $fresh @checks -PendingExtraction
            Assert-TradeRecovery $fresh $proof -Staged
        } else {
            $baseline = if ($PendingExtraction) { $source } else { $Profile }
            & $verifier -BeforeProfile $baseline -Profile $fresh @checks
        }
        $start = [datetime]::UtcNow
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
        foreach ($role in 'Host','Guest') { Assert-AuditLog $role $fresh $start $expected[$role] }
        if ($recover) {
            & $verifier -Profile $fresh @checks
            Assert-TradeRecovery $fresh $proof
            Write-Host 'PASS recovered the exact staged buyer account and preserved the pre-extraction backup.'
        } else {
            & $verifier -BeforeProfile $baseline -Profile $fresh @checks
            Write-Host "PASS reopen $pass with both original ledgers, one extracted purchase and unchanged accounts."
        }
        $source = $fresh
    }
    if ($PendingExtraction) {
        & $verifier -Profile $Profile @checks -PendingExtraction
        Assert-TradeRecovery $Profile $proof -Staged
    }
} finally {
    foreach ($key in $previous.Keys) {
        if ($null -eq $previous[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
    }
}
