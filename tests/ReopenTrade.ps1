# Reopen the extracted purchase in two consecutive fresh pairs, never in the source profile.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$Profile, [Parameter(Mandatory)][int]$TradeSeed,
      [switch]$PendingExtraction, [switch]$CheckObjectives, [switch]$ArmsOrder, [switch]$BeforeCredit, [switch]$BlockedTube, [ValidateRange(0,2)][int]$TutorialRecipients)
$stageMode = @{ PendingExtraction=$true }
if ($BlockedTube) {
    if ($PendingExtraction) { throw 'Ambiguous extraction stage.' }
    $stageMode = @{ BlockedTube=$true }
    $PendingExtraction = $true
}
$ErrorActionPreference = 'Stop'
if ($PendingExtraction -and $CheckObjectives) { throw 'Pending extraction precedes guest objective credit.' }
if ($ArmsOrder -and ($PendingExtraction -or $CheckObjectives)) { throw 'Use -ArmsOrder without -PendingExtraction or -CheckObjectives.' }
$project = Split-Path -Parent $PSScriptRoot
$lab = Join-Path $project 'build/lab'
$checks = @{ TradePark=$true; TradeExtract=$true; TradeSeed=$TradeSeed }
if ($BeforeCredit) {
    if (!$ArmsOrder -or !$PSBoundParameters.ContainsKey('TutorialRecipients')) { throw 'Missing Arms recovery payout evidence.' }
}
if ($PSBoundParameters.ContainsKey('TutorialRecipients')) { $checks.TutorialRecipients = $TutorialRecipients }
$verifier = Join-Path $PSScriptRoot 'VerifyRestartAccounts.ps1'
if ($PendingExtraction) { & $verifier -Profile $Profile @checks @stageMode }
else { & $verifier -Profile $Profile @checks }

# Read the expected log messages from the already validated source RCC2 accounts.
# Each process must report its own ledger, including the buyer's actual tutorial XP.
function Read-ExpectedAudit([string]$Folder,[switch]$Staged) {
    $account = Get-ChildItem -LiteralPath $Folder -File -Filter '*.account' -Force
    if ($Staged -and $BlockedTube) { $account = Get-ChildItem -LiteralPath (Split-Path -Parent $Folder) -Filter 'tube-*.pending' -File }
    elseif ($Staged) { $account = Get-Item -LiteralPath "$($account.FullName).extract" -Force }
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
        $primary = if ($BlockedTube) { (Get-ChildItem -LiteralPath $slotPath -Filter 'tube-*.pending' -File).FullName } else { "$primary.extract" }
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

function Assert-TradeObjectives([guid]$Id,[switch]$ArmsOrder,[switch]$PendingCredit) {
    $file = "$lab/PairHost/profiles/$Id/coop/slot-1/WorkOrders.json.gz"
    $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($stream)
    try { $data = ($reader.ReadToEnd() | ConvertFrom-Json).Data } finally { $reader.Dispose() }
    if ($ArmsOrder) {
        $order = 'extref://footlong.base/wo_armsprocurement'
        $keys = @($order + '_0')
        $progress = if ($PendingCredit) { 0 } else { 1 }
        if ($BeforeCredit -and ([bool]$data.PendingFirearm -ne $PendingCredit.IsPresent)) {
            throw 'Unexpected pending firearm decision.'
        }
        $goal = 3
        foreach ($field in 'RunningWorkOrdersRefs','UnlockedWorkOrdersRefs','CompletedWorkOrdersRefs') {
            $refs = $data.$field
            $expected = if ($field -eq 'CompletedWorkOrdersRefs') { 0 } else { 1 }
            if ($refs -isnot [array] -or @($refs | Where-Object { $_ -isnot [string] }).Count -or
                @($refs -ceq $order).Count -ne $expected -or @($refs -eq $order).Count -ne $expected) {
                throw 'Missing active Arms Procurement order.'
            }
        }
    } else {
        $keys = 'extref://retubed.coop/Trial_5','extref://retubed.coop/Trial_6'
        $progress = 3
        $goal = 100
    }
    foreach ($key in $keys) {
        $value = $data.ObjectiveProgress.PSObject.Properties[$key]
        $target = if ($null -ne $data.ObjectiveProgressTarget) { $data.ObjectiveProgressTarget.PSObject.Properties[$key] }
        if ($value.Name -cne $key -or ($value.Value -isnot [long] -and $value.Value -isnot [int]) -or $value.Value -ne $progress -or
            ($null -ne $target -and ($target.Name -cne $key -or ($target.Value -isnot [long] -and $target.Value -isnot [int]) -or $target.Value -ne $goal)) -or
            $data.CompletedObjectives -isnot [array] -or $data.CompletedObjectives -contains $key) {
            throw "Wrong guest objective checkpoint for $key."
        }
    }
}

function Assert-AuditLog([string]$Role,[guid]$Session,[datetime]$Since,[string]$Expected,[switch]$CheckObjectives,[switch]$ArmsOrder) {
    $pair = Join-Path $lab "Pair$Role"
    $logs = @(Get-ChildItem -LiteralPath "$pair/logs" -File -Filter 'player_*.log' |
        Where-Object { $_.CreationTimeUtc -ge $Since })
    if ($logs.Count -ne 1) { throw "Expected one new $Role process." }
    $log = $logs[0]
    $lines = @(Get-Content -LiteralPath $log.FullName)
    if ($BlockedTube -and @($lines -cmatch '^\[Tube\] Recovered held extractions count=').Count -ne [int]($Role -eq 'Host' -and $pass -eq 1)) { throw 'Unexpected held recovery count.' }
    $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
    $folder = Join-Path $pair "profiles\$Session"
    if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $folder") {
        throw "Wrong $Role reopen profile."
    }
    $summary = @(Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3)
    if ($summary.Count -ne 3 -or (Split-Path -Leaf $summary[0]) -cne $log.Name -or
        $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        @($lines -cmatch '^\[PortTest\] gap coverage final: ').Count -ne 1 -or
        $lines -match '^\[(?:Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\w[\w.]*Exception:|^\[Campaign\] Generated seed=') {
        throw "Unexpected gameplay or unclean $Role shutdown."
    }
    $events = @($lines -cmatch '\[Orders\] (?:Reopened ledger=|PASS payout restart )' -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] ','')
    if ($events.Count -ne 2 -or $events[0] -cne $Expected -or $events[1] -cne '[Orders] PASS payout restart audit') {
        throw "Wrong $Role ledger, balance, stash, XP or audit sequence."
    }
    if (($CheckObjectives -or $ArmsOrder) -and $Role -eq 'Host') {
        if ($BeforeCredit -and @($lines -ceq '[Orders] Recovered one committed firearm objective.').Count -ne [int]($pass -eq 1)) {
            throw 'Unexpected number of recovered firearms.'
        }
        $marker = if ($ArmsOrder) { '[Orders] PASS reopened guest order firearms=1/3' }
                  else { '[Orders] PASS reopened guest objectives tube=3 extraction=3' }
        $orders = @($lines -cmatch '\[Orders\] (?:(?:Restored|Recovered) host work orders|PASS reopened guest |Reopened ledger=)' -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] ','')
        if ($orders.Count -ne 3 -or $orders[0] -cne '[Orders] Restored host work orders.' -or
            $orders[1] -cne $marker -or $orders[2] -cne $Expected) {
            throw 'Missing or inconsistent restored guest objectives.'
        }
    } elseif ($lines -cmatch '\[Orders\] PASS reopened guest ') {
        throw 'Unexpected restored guest objective evidence.'
    }
}

$slot = "$lab/PairHost/profiles/$Profile/coop/slot-1"
if ($CheckObjectives -or $ArmsOrder) { Assert-TradeObjectives $Profile -ArmsOrder:$ArmsOrder -PendingCredit:$BeforeCredit }
$expected = @{ Host=(Read-ExpectedAudit "$slot/host"); Guest=(Read-ExpectedAudit "$slot/guests" -Staged:$PendingExtraction) }
if ($PendingExtraction) { $proof = @(Get-TradeRecoveryProof $Profile -Staged) }
$settings = @{ RETUBED_COOP_TRADE_INTERRUPT=$null; RETUBED_COOP_TRIAL_PAYOUT='audit'; RETUBED_COOP_TRIAL_TRADE_AUDIT='1' }
if ($checks.ContainsKey("TutorialRecipients")) { $settings.RETUBED_COOP_TRIAL_TUTORIAL_RECIPIENTS = [string]$TutorialRecipients }
if ($CheckObjectives) { $settings.RETUBED_COOP_TRIAL_TRADE_OBJECTIVES = '1' }
if ($ArmsOrder) { $settings.RETUBED_COOP_TRIAL_ARMS_ORDER = '1' }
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
            & $verifier -Profile $fresh @checks @stageMode
            Assert-TradeRecovery $fresh $proof -Staged
        } else {
            $baseline = if ($PendingExtraction) { $source } else { $Profile }
            & $verifier -BeforeProfile $baseline -Profile $fresh @checks
        }
        if ($CheckObjectives -or $ArmsOrder) { Assert-TradeObjectives $fresh -ArmsOrder:$ArmsOrder -PendingCredit:($BeforeCredit -and $pass -eq 1) }
        $start = [datetime]::UtcNow
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
        foreach ($role in 'Host','Guest') {
            Assert-AuditLog $role $fresh $start $expected[$role] -CheckObjectives:$CheckObjectives -ArmsOrder:$ArmsOrder
        }
        if ($CheckObjectives -or $ArmsOrder) { Assert-TradeObjectives $fresh -ArmsOrder:$ArmsOrder }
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
        & $verifier -Profile $Profile @checks @stageMode
        Assert-TradeRecovery $Profile $proof -Staged
    }
} finally {
    foreach ($key in $previous.Keys) {
        if ($null -eq $previous[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
    }
}
