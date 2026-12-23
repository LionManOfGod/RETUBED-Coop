[CmdletBinding()]
param([Parameter(Mandatory)][guid]$CompletedProfile,[switch]$Complete,[switch]$Shortcut,[switch]$Reward,[switch]$Extract,
    [switch]$FacilityShuffle)
if ($Shortcut) { $Complete = [switch]$true }
if ($Complete -and $Extract) { throw 'Choose one route, early extraction or campaign completion.' }
$wipe = !$Complete -and !$Extract
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$session = [guid]::NewGuid()
& "$PSScriptRoot/RestorePair.ps1" -SourceProfile $CompletedProfile -NewProfile $session
$slot = "$lab/PairHost/profiles/$session/coop/slot-1"
$history = "$slot/run-history.json"
$first = @(Get-Content -LiteralPath $history -Raw | ConvertFrom-Json)
if ($first.Count -ne 1 -or $first[0].died -or $first[0].depthLevel -ne 5) { throw 'Expected one successful six-facility run.' }

function Assert-ShuffledRepeat {
    # The fixed seed keeps Reach first. The completed host profile unlocks
    # Infected Reach even when the guest would select Upper Reach locally.
    $baseline = $null
    foreach ($role in 'Host','Guest') {
        $log = Get-ChildItem "$lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $lines = Get-Content -LiteralPath $log.FullName
        $seeds = @($lines -cmatch '^\[Info\s*:\s*Facility Shuffle\] Seed ')
        $orders = @($lines -cmatch '^\[Campaign\] Facility Shuffle order=')
        $levels = @($lines -cmatch '^\[Campaign\] Generated seed=')
        if (!($lines -match "$session") -or
            @($lines -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Facility Shuffle 1\.15\.0\]$').Count -ne 1 -or
            @($lines -match '^\[(Error|Fatal)\s*:\s*Facility Shuffle\]').Count -or
            $seeds.Count -ne 1 -or $seeds[0] -cnotmatch '^\[Info\s*:\s*Facility Shuffle\] Seed -2000510018: ' -or
            $orders.Count -ne 1 -or $orders[0] -cne '[Campaign] Facility Shuffle order=0,3,4,2,1,5') {
            throw "Missing or incorrect $role Shuffle repeat route."
        }
        if (!$levels.Count -or (!$Complete -and $levels.Count -ne 1) -or
            $levels[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=extref://footlong\.base/FacilityLevel/FLevel_Bunker1_InfectedReach rooms=[1-9]\d* layout=(?!00000000)[0-9A-F]{8}$') {
            throw "$role did not generate Infected Reach first on the repeat run."
        }
        if ($role -eq 'Guest') {
            $routes = @($lines -cmatch '^\[Campaign\] Applying host route ')
            # Bit 30 marks Shuffle. The native Infected Reach route with weather is 3.
            if ($routes.Count -ne 1 -or $routes[0] -cne "[Campaign] Applying host route $((1 -shl 30) -bor 3)" -or
                [array]::IndexOf($lines,$routes[0]) -ge [array]::IndexOf($lines,$levels[0])) {
                throw 'Guest did not apply the shuffled host variant before generation.'
            }
        }
        $proof = @($seeds[0],$levels[0])
        if ($baseline -and (Compare-Object $baseline $proof -CaseSensitive -SyncWindow 0)) {
            throw 'Different shuffled order or opening layout on the two peers.'
        }
        $baseline = $proof
    }
    Write-Host "PASS shuffled host variant on both peers. $($baseline[1])"
}

function Read-Orders {
    $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($stream)
    try { ($reader.ReadToEnd() | ConvertFrom-Json).Data } finally { $reader.Dispose() }
}
function Read-Accounts([hashtable]$seeds,[int]$count=1,[switch]$Initial) {
    foreach ($role in @('host','guests')) {
        $files = @(Get-ChildItem "$slot/$role/*.account")
        if ($files.Count -ne 1) { throw "Expected one $role account." }
        $reader = [IO.BinaryReader]::new($files[0].OpenRead())
        try {
            $reader.BaseStream.Position = 20
            $balance = $reader.ReadInt32()
            if ($Initial) {
                # Match CampaignStorage's repeat trial before starting either game.
                $expectedCash = if ($role -eq 'host') { 40 } else { 0 }
                if ($balance -ne $expectedCash) { throw "Expected $expectedCash cash in the completed $role account." }
            }
            if ($reader.ReadInt32() -ne $count) { throw "Expected $count $role extractions." }
            $seeds[$role] = @()
            $priorItem = ''
            for ($i=0; $i -lt $count; $i++) {
                $bytes = $reader.ReadBytes($reader.ReadInt32())
                if (!$i -and $Complete) { $priorItem = [Convert]::ToBase64String($bytes) }
                $item = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
                if ($item.Objects.Count -ne 1 -or $item.Objects[0].ItemDef -ne 'extref://footlong.base/MetalContainer_Small') {
                    throw "Unexpected $role item at $i."
                }
                if (![int]$item.Objects[0].InstanceSeed) { throw "Missing $role instance seed at $i." }
                $seeds[$role] += [int]$item.Objects[0].InstanceSeed
            }
            $ledger = $reader.ReadBytes([int]($reader.BaseStream.Length-$reader.BaseStream.Position))
            if (!$Reward) {
                "$role $($files[0].Name) $balance $([Convert]::ToBase64String($ledger)) $priorItem"
                continue
            }
            $reader.BaseStream.Position -= $ledger.Length
            if ($reader.ReadInt32() -ne 0x3152574F) { throw 'Missing reward ledger.' }
            $ledgerId = [guid]::new($reader.ReadBytes(16))
            $totals = @(foreach ($field in 1..4) { $reader.ReadInt32() })
            $paid = $reader.ReadInt32()
            $receipts = @(for ($i=0; $i -lt $paid; $i++) {
                [Text.Encoding]::UTF8.GetString($reader.ReadBytes($reader.ReadInt32()))
            })
            if ($reader.BaseStream.Position -ne $reader.BaseStream.Length -or
                @($receipts | Sort-Object -Unique).Count -ne $paid) { throw "Invalid $role receipts." }
            [pscustomobject]@{
                Owner=$files[0].Name; Balance=$balance; Ledger=$ledgerId; Totals=$totals
                Payments=$receipts; Prior=$priorItem; Last=[Convert]::ToBase64String($bytes)
            }
        } finally { $reader.Dispose() }
    }
}
$priorSeeds = @{}
$accounts = @(Read-Accounts $priorSeeds -Initial)
$orders = Read-Orders
$vars = @{
    RETUBED_COOP_TRIAL_REWARD = [int]$Reward.IsPresent
    RETUBED_COOP_TRIAL_HUB_EXIT = [int]$Extract.IsPresent
    RETUBED_COOP_TRIAL_WIPE = [int]$wipe
    RETUBED_COOP_TRIAL_REPEAT = '1'
    RETUBED_COOP_TRIAL_SEED = '-2000510018'
    RETUBED_COOP_TRIAL_CHAIN = [int]$Complete.IsPresent
    RETUBED_COOP_TRIAL_FULL = [int]$Complete.IsPresent
    RETUBED_COOP_TRIAL_NEXT = [int]$Complete.IsPresent
    RETUBED_COOP_TRIAL_ALTERNATE = [int]$Shortcut.IsPresent
    RETUBED_COOP_TRIAL_CARD = [int]$Shortcut.IsPresent
    RETUBED_COOP_TRIAL_TRANSIT = $null
}
$prior = @{}
try {
    foreach ($name in $vars.Keys) {
        $prior[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$vars[$name])
    }
    Write-Host "Second campaign profile $session"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session -FacilityShuffle:$FacilityShuffle
    if ($FacilityShuffle) { Assert-ShuffledRepeat }
    if ($Complete) { & "$PSScriptRoot/VerifyCampaign.ps1" -Session $session -Shortcut:$Shortcut -FacilityShuffle:$FacilityShuffle }
    $runs = @(Get-Content -LiteralPath $history -Raw | ConvertFrom-Json)
    if ($runs.Count -ne 2 -or $runs[1].died -ne $wipe -or ($runs[0] | ConvertTo-Json -Compress) -cne ($first[0] | ConvertTo-Json -Compress)) {
        throw 'Previous run changed or unexpected second outcome.'
    }
    $expected = if ($Complete) { 2 } else { 1 }
    $currentSeeds = @{}
    if ($Reward) {
        $current = @(Read-Accounts $currentSeeds ($expected+1))
        $delta = @(3,4,5,11)
        foreach ($i in 0,1) {
            $old = $accounts[$i]
            $new = $current[$i]
            if ($old.Owner -ne $new.Owner -or $old.Ledger -ne $new.Ledger -or $old.Prior -cne $new.Prior -or
                $new.Balance -ne ($old.Balance+23)) { throw "Owner, ledger, stash or payout mismatch for account $i." }
            foreach ($j in 0..3) {
                if ($new.Totals[$j] -ne ($old.Totals[$j]+$delta[$j])) { throw "Unexpected reward total $j on account $i." }
            }
            $added = @($new.Payments | Where-Object { $_ -cnotin $old.Payments } | Sort-Object)
            if ($added.Count -ne 3 -or $new.Payments.Count -ne ($old.Payments.Count+3) -or
                @($added -match '^generated/[a-f0-9]{32}$').Count -ne 2 -or @($added -match '^extref://').Count -ne 1) {
                throw "Unexpected payment receipts for account $i."
            }
            if ($i -and ((Compare-Object $added $hostPayments -CaseSensitive) -or $current[0].Last -cne $new.Last)) {
                throw 'Players received different assignment receipts or loot.'
            }
            $hostPayments = $added
        }
        Write-Host 'PASS equal story and generated payouts, previous receipts preserved, matching new loot.'
    } elseif (Compare-Object $accounts @(Read-Accounts $currentSeeds $expected) -SyncWindow 0) { throw 'Wallet, owner or reward ledger changed.' }
    $log = Get-ChildItem "$lab/PairHost/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $extracted = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Tube\] Host extracting seed=(-?\d+) abandoned=(-?\d+)$')
    $guest = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Tube\] Guest extracted seed=(-?\d+)$')
    if ($extracted.Count -ne 1 -or $guest.Count -ne 1 -or
        !(Select-String -LiteralPath $log.FullName -SimpleMatch "$session" -Quiet)) {
        throw 'Missing unique host and guest extraction identities for this session.'
    }
    $intended = @{ host=[int]$extracted[0].Matches[0].Groups[1].Value; guests=[int]$guest[0].Matches[0].Groups[1].Value }
    $loose = [int]$extracted[0].Matches[0].Groups[2].Value
    $withdrawn = $priorSeeds.host + $priorSeeds.guests
    foreach ($role in 'host','guests') {
        $saved = $currentSeeds[$role]
        $other = if ($role -eq 'host') { 'guests' } else { 'host' }
        if ($saved[$expected-1] -ne $intended[$role] -or $loose -in $saved -or
            @($saved | Where-Object { $_ -eq $intended[$role] }).Count -ne 1 -or
            $intended[$role] -in $currentSeeds[$other] -or
            (!$Complete -and @($saved | Where-Object { $_ -in $withdrawn }).Count)) {
            throw "Wrong $role extraction, abandoned loot credited or withdrawn item replayed."
        }
    }
    Write-Host 'PASS each account retained its own extraction and neither received the abandoned item.'
    $after = Read-Orders
    foreach ($ref in $orders.CompletedWorkOrdersRefs) {
        if ($ref -notin $after.CompletedWorkOrdersRefs) { throw "Lost completed order $ref" }
    }
    foreach ($group in @('CoopFlags','ObjectiveProgress')) {
        foreach ($field in $orders.$group.PSObject.Properties) {
            $value = $after.$group.PSObject.Properties[$field.Name]
            # Early fixtures counted both extractors. These two synthetic
            # objectives now count only the guest, once per extraction.
            if ($group -eq 'ObjectiveProgress' -and $field.Name -cmatch '^extref://retubed\.coop/Trial_[56]$' -and
                $field.Value -eq 2 -and $value -and $value.Value -eq 1) { continue }
            if (!$value -or $value.Value -lt $field.Value) { throw "Lost $group $($field.Name)" }
        }
    }
    if ($Extract) {
        Write-Host 'PASS second run early extraction, previous history and progress preserved.'
        return
    }
    if ($Complete) {
        Write-Host 'PASS two extractions, unchanged first history and stash entries, both wallets, ledgers and order progress.'
        return
    }
    Write-Host 'PASS earlier extraction and new wipe, both wallets, private stashes, reward ledgers, flags and order progress.'
} finally {
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
