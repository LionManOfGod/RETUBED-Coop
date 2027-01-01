[CmdletBinding()]
param([datetime]$VerifySince, [switch]$Downed, [ValidatePattern('^player_\d{8}_\d{6}\.log$')][string]$RejectedLayout, [switch]$KeepEquipment, [switch]$Stacks, [switch]$HandStacks, [switch]$PrivateGrid, [switch]$OfflineHost, [switch]$SecondFacility, [switch]$ParkedReward, [switch]$VerifyDrops, [switch]$EarlyReturn, [datetime]$VerifyUntil, [switch]$ColdReturn, [switch]$ShortSlides, [switch]$TradeHand, [switch]$TradePark, [switch]$HostPickup, [switch]$DelayConfirmation, [switch]$TradeExtract, [switch]$InterruptExtract, [switch]$PendingExtraction, [switch]$CheckObjectives, [switch]$ArmsOrder, [switch]$BeforeCredit, [switch]$BlockedTube, [hashtable]$TradeResult, [switch]$RescueRelease, [switch]$RescueDeparture, [switch]$PaidKit)
$ErrorActionPreference = 'Stop'
if ($PaidKit -and (!$KeepEquipment -or $SecondFacility -or $VerifySince -or $Stacks -or $HandStacks -or $OfflineHost -or $ColdReturn)) {
    throw 'Use -PaidKit with -KeepEquipment on a fresh first level.'
}
if ($Downed -and (!$VerifySince -or !$SecondFacility)) { throw "Downed evidence requires a shuffled second facility replay." }
$project = Split-Path -Parent $PSScriptRoot
if ($null -ne $TradeResult -and $TradeResult.Count -ne 0) { throw 'Supply an empty trade result table for each run.' }
if ($PSBoundParameters.ContainsKey('VerifyUntil') -and
    (!$PSBoundParameters.ContainsKey('VerifySince') -or $VerifyUntil -le $VerifySince)) {
    throw 'Use -VerifyUntil only with an earlier -VerifySince to replay an archived pair.'
}
if ($TradeHand -and (!$ColdReturn -or !$ShortSlides -or $TradePark -or $HostPickup -or
    $DelayConfirmation -or $TradeExtract -or $Stacks -or $HandStacks -or $PrivateGrid -or $OfflineHost -or
    $SecondFacility -or $ParkedReward -or $VerifyDrops -or $EarlyReturn -or $KeepEquipment -or
    $RescueRelease -or $null -ne $TradeResult)) {
    throw 'Use -TradeHand only with -ColdReturn -ShortSlides and optional archive dates.'
}
if ($RescueDeparture -and !$RescueRelease) { throw 'Use -RescueDeparture with -RescueRelease.' }
if ($RescueRelease -and (!(($ColdReturn -and $ShortSlides -and !$VerifyDrops) -or
    ($VerifyDrops -and !$ColdReturn -and !$ShortSlides)) -or $Stacks -or $HandStacks -or
    $EarlyReturn -or $SecondFacility -or $KeepEquipment -or $PrivateGrid -or $OfflineHost -or
    $ParkedReward -or $TradePark -or $null -ne $TradeResult)) {
    throw 'Use -RescueRelease with either -ColdReturn -ShortSlides or -VerifyDrops and optional archive dates.'
}
if ($HandStacks) {
    if ($Stacks) { throw 'Use either -Stacks or -HandStacks per trial.' }
    $SecondFacility = $true
}
if ($VerifyDrops -and $KeepEquipment) { throw 'Drop verification requires a transfer.' }
if ($EarlyReturn -and $KeepEquipment) { throw 'Early return requires normal equipment drops.' }
if ($ShortSlides -and !$ColdReturn) { throw 'Use -ShortSlides only with -ColdReturn.' }
if ($ColdReturn -and ($KeepEquipment -or $VerifyDrops -or $EarlyReturn -or $SecondFacility)) {
    throw 'Cold return requires first-facility normal drops and a single interruption.'
}
if ($TradePark -and ((!$VerifyDrops -and !($ColdReturn -and $ShortSlides)) -or
    $EarlyReturn -or $SecondFacility -or $Stacks -or $PrivateGrid -or $OfflineHost -or $ParkedReward)) {
    throw 'Use -TradePark with either -ColdReturn -ShortSlides or -VerifyDrops and no other trial switches.'
}
if ($HostPickup -and !($TradePark -and $VerifyDrops)) {
    throw 'Use -HostPickup only with -TradePark -VerifyDrops.'
}
if ($DelayConfirmation -and !($TradePark -and $ColdReturn -and $ShortSlides)) {
    throw 'Use -DelayConfirmation only with -TradePark -ColdReturn -ShortSlides.'
}
if ($TradeExtract -and (!($TradePark -and $ColdReturn -and $ShortSlides) -or $DelayConfirmation)) {
    throw 'Use -TradeExtract only with -TradePark -ColdReturn -ShortSlides and no confirmation delay.'
}
if ($InterruptExtract -and !$TradeExtract) { throw 'Use -InterruptExtract only with -TradeExtract.' }
if ($PendingExtraction -and !$InterruptExtract) { throw 'Use -PendingExtraction only with -InterruptExtract.' }
if ($ArmsOrder -and (!$TradeExtract -or $PendingExtraction -or $CheckObjectives)) {
    throw 'Use -ArmsOrder only with -TradeExtract and without -PendingExtraction or -CheckObjectives.'
}
if ($CheckObjectives -and (!$TradeExtract -or $PendingExtraction)) {
    throw 'Use -CheckObjectives only with -TradeExtract and without -PendingExtraction.'
}
if ($BeforeCredit -and (!$ArmsOrder -or !$InterruptExtract)) { throw 'Missing interrupted Arms order.' }
if ($BlockedTube -and (!$InterruptExtract -or !$TradeExtract -or $PendingExtraction -or $ArmsOrder -or $CheckObjectives)) { throw 'Use a separate blocked extraction interruption.' }
$variables = @{
    RETUBED_COOP_TRIAL_BLOCKED_TUBE = [int]$BlockedTube.IsPresent
    RETUBED_COOP_TRIAL_BEFORE_CREDIT = [int]$BeforeCredit.IsPresent
    RETUBED_COOP_TRIAL_PENDING_EXTRACTION = [int]$PendingExtraction.IsPresent
    RETUBED_COOP_TRIAL_TRADE_OBJECTIVES = [int]$CheckObjectives.IsPresent
    RETUBED_COOP_TRIAL_ARMS_ORDER = [int]$ArmsOrder.IsPresent
    RETUBED_COOP_TRADE_INTERRUPT = $null
    RETUBED_COOP_TRIAL_TRADE_EXTRACT = [int]$TradeExtract.IsPresent
    RETUBED_COOP_TRIAL_SAVE_RETRY = [int]$TradeExtract.IsPresent
    RETUBED_COOP_TRIAL_TRADE_DELAY = [int]$DelayConfirmation.IsPresent
    RETUBED_COOP_TRIAL_TRADE_PICKUP = [int]$HostPickup.IsPresent
    RETUBED_COOP_TRIAL_TRADE = [int]($TradePark -or $TradeHand)
    RETUBED_COOP_TRIAL_TRADE_PARK = [int]($TradePark -or $TradeHand)
    RETUBED_COOP_TRIAL_TRADE_HAND = [int]$TradeHand.IsPresent
    RETUBED_COOP_TRIAL_TRADE_LATE = [int]($TradePark -and $VerifyDrops)
    RETUBED_COOP_TRIAL_REPEAT_HANDS = 0
    RETUBED_COOP_TRIAL_SHORT_SLIDES = [int]$ShortSlides.IsPresent
    RETUBED_COOP_TRIAL_COLD_RETURN = [int]$ColdReturn.IsPresent
    RETUBED_COOP_TRIAL_EARLY_RETURN = [int]$EarlyReturn.IsPresent
    RETUBED_COOP_TRIAL_VERIFY_DROPS = [int]$VerifyDrops.IsPresent
    RETUBED_COOP_TRIAL_TRAVEL_HANDS = [int]$HandStacks.IsPresent
    RETUBED_COOP_TRIAL_REJOIN_STACKS = [int]$Stacks.IsPresent
    RETUBED_COOP_TRIAL_REJOIN = 'write'
    RETUBED_COOP_TRIAL_PARKED_REWARD = [int]$ParkedReward.IsPresent
    RETUBED_COOP_TRIAL_REJOIN_SECOND = [int]$SecondFacility.IsPresent
    RETUBED_COOP_TRIAL_MENU = '0'
    RETUBED_COOP_TRIAL_REJOIN_GRID = [int]$PrivateGrid.IsPresent
    RETUBED_COOP_TRIAL_KEEP = [int]$KeepEquipment.IsPresent
    RETUBED_COOP_TRIAL_LOADOUT = $(if ($PaidKit) { "restart" } else { "0" })
    RETUBED_COOP_TRIAL_SEED = '-2000510018'
    RETUBED_COOP_TRIAL_GUN_GRID = '1'
    RETUBED_COOP_TRIAL_DISCONNECT = '1'
}
if ($RescueRelease) {
    $variables.RETUBED_COOP_TRIAL_RESCUE_ROOM = 'release'
    $variables.RETUBED_COOP_TRIAL_RESCUE_DEPARTURE = [int]$RescueDeparture.IsPresent
    $variables.RETUBED_COOP_TRIAL_SEED = '313005738'
    $variables.RETUBED_COOP_PURCHASE_LAB = $null
}
if ($TradeHand) { $variables.RETUBED_COOP_PURCHASE_LAB = $null }
if ($TradePark -or $RescueRelease -or $TradeHand) {
    # Do not inherit another checkout, payout or campaign fixture.
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        if (!$variables.ContainsKey($entry.Name)) { $variables[$entry.Name] = $null }
    }
}

function Assert-ParkedTrade($logs, [switch]$Late, [switch]$HostPickup, [switch]$DelayConfirmation, [switch]$TradeExtract, [switch]$InterruptExtract, [switch]$PendingExtraction, [switch]$CheckObjectives, [switch]$ArmsOrder, [switch]$BeforeCredit, [switch]$BlockedTube, [hashtable]$TradeResult) {
    if ($PendingExtraction -and !($TradeExtract -and $InterruptExtract)) { throw 'Pending extraction requires interruption.' }
    if ($ArmsOrder -and (!$TradeExtract -or $PendingExtraction -or $CheckObjectives)) {
        throw 'Arms order requires extraction without pending or synthetic objectives.'
    }
    if ($CheckObjectives -and (!$TradeExtract -or $PendingExtraction)) {
        throw 'Objective verification requires extraction without a pending decision.'
    }
    $server = @(Get-Content -LiteralPath $logs[0].FullName)
    $writer = @(Get-Content -LiteralPath $logs[1].FullName)
    $reader = @(Get-Content -LiteralPath $logs[2].FullName)
    if ($reader -cmatch '\[Trade(?:Park)?\]') {
        throw 'Replacement guest repeated the trade fixture.'
    }
    $stages = @($server -cmatch '^\[TradePark\] PASS \w+ owner=')
    $names = 'hub','restored','holstered','parked'
    if ($Late) { $names += 'released' }
    if ($HostPickup) {
        if (!$Late) { throw 'Host pickup requires late release.' }
        $names += 'taken'
    }
    $names += 'returned'
    if ($stages.Count -ne $names.Count) { throw 'Missing or repeated traded weapon stage.' }
    for ($i=0; $i -lt $names.Count; $i++) {
        $released = $Late -and $names[$i] -in 'released','taken','returned'
        $taken = $HostPickup -and $names[$i] -in 'taken','returned'
        $ownerPattern = if ($released -and !$taken) { '0' } else { '[1-9]\d*' }
        $pattern = '^\[TradePark\] PASS ' + $names[$i] +
            " owner=($ownerPattern)" + ' seed=(-?[1-9]\d*) id=([1-9]\d*) epoch=([1-9]\d*) fingerprint=([A-F0-9]{64})$'
        if ($stages[$i] -cnotmatch $pattern) { throw "Invalid traded weapon evidence for $($names[$i])." }
        $owner,$seed,$item,$epoch,$fingerprint = $Matches[1..5]
        if (!$i) {
            $buyer,$originalSeed,$hubId,$hubEpoch,$originalHash = $owner,$seed,$item,$epoch,$fingerprint
        } elseif ((!$released -and $owner -ne $buyer) -or $seed -ne $originalSeed -or $fingerprint -cne $originalHash) {
            throw 'Traded pistol changed owner, seed or serialized state.'
        } elseif ($i -eq 1) {
            # Native travel can allocate a new shared ID. Holstering advances its epoch once.
            $facilityId = $item
            $storedEpoch = [uint64]$epoch + 1
        } elseif ($item -ne $facilityId -or [uint64]$epoch -ne ($storedEpoch + [int]$released)) {
            throw 'Traded pistol lost its original holster lease.'
        }
        if ($taken) {
            if ($names[$i] -eq 'taken') { $hostOwner = $owner }
            if ($owner -eq $buyer -or $owner -ne $hostOwner) {
                throw 'Host pickup changed owner or reverted to the original buyer.'
            }
        }
    }
    $serverProof = @(
        '[Trade] PASS reopened both accounts and matched all three weapon parts'
        '[TradePark] PASS locked withdrawal preserved both accounts and all shared roots.'
        "[TradePark] PASS withdrawal retry id=$hubId seed=$originalSeed"
        "[TradePark] PASS host right grip id=$hubId epoch=$hubEpoch"
        $stages
        if ($HostPickup) {
            $pickupEpoch = $storedEpoch + 1
            "[TradePark] PASS native host right grip id=$facilityId epoch=$pickupEpoch shots=0"
        }
    )
    $writerProof = @(
        '[Trade] PASS loaded magazine, live chamber and suppressor preview'
        "[TradePark] PASS guest right grip id=$hubId epoch=$hubEpoch"
        "[TradePark] PASS holstered shared pistol id=$facilityId epoch=$storedEpoch"
    )
    foreach ($peer in 0,1) {
        $text = if ($peer) { $writer } else { $server }
        $proof = if ($peer) { $writerProof } else { $serverProof }
        $events = @($text -cmatch '\[Trade(?:Park)?\] PASS ' -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] ','')
        if (!$events.Count -or (Compare-Object $proof $events -CaseSensitive -SyncWindow 0)) {
            throw "Invalid sale, lock, withdrawal or grip sequence in $($logs[$peer].Name)."
        }
        $generation = @($text -cmatch '^\[Campaign\] Generated seed=-2000510018 ')
        if ($generation.Count -ne 1) { throw 'Missing unique trade facility.' }
        $at = [array]::IndexOf($text,$generation[0])
        if ($peer) {
            if ($text[0..$at] -cmatch '\[TradePark\] PASS holstered shared pistol' -or
                $text[$at..($text.Count-1)] -cmatch '\[TradePark\] PASS guest right grip') {
                throw 'Guest did not carry the traded pistol across travel.'
            }
        } elseif ([array]::IndexOf($text,$stages[0]) -ge $at -or [array]::IndexOf($text,$stages[1]) -le $at) {
            throw 'Host did not restore the traded pistol after travel.'
        }
    }
    $armed = '\[Orders\] PASS armed guest order'
    $starts = @($server -cmatch $armed)
    $withdrawal = @($server -cmatch '\[TradePark\] PASS locked withdrawal ')
    if ($starts.Count -ne [int]$ArmsOrder.IsPresent -or $writer -cmatch $armed -or $reader -cmatch $armed -or
        ($ArmsOrder -and ($starts[0] -cne '[Orders] PASS armed guest order firearms=0/3' -or
            [array]::IndexOf($server,$starts[0]) -ge [array]::IndexOf($server,$withdrawal[0])))) {
        throw 'Invalid host Arms order before withdrawal.'
    }
    $profiles = @($server -cmatch '^\[Recomp\] user data folder ')
    if ($profiles.Count -ne 1 -or $profiles[0] -cnotmatch '[\\/]PairHost[\\/]profiles[\\/]([a-fA-F0-9-]{36})$') {
        throw 'Missing original host profile for parked trade.'
    }
    $profileId = [guid]::ParseExact($Matches[1],'D')
    $waiting = '\[Rejoin\] PASS native pocket waiting'
    $waits = @($server -cmatch $waiting)
    if ($waits.Count -ne [int]$DelayConfirmation.IsPresent -or $writer -cmatch $waiting -or $reader -cmatch $waiting) {
        throw 'Unexpected, missing or repeated native pocket wait.'
    }
    if ($DelayConfirmation) {
        $gap = @($server -cmatch '\[Rejoin\] fresh process ')
        $waitAt = [array]::IndexOf($server,$waits[0])
        if ($Late -or $gap.Count -ne 1 -or $gap[0] -cnotmatch '^\[Info\s+:Multiplayer by LionManOfGod\] \[Rejoin\] fresh process gapMs=\d+ routes=1$' -or
            $waits[0] -cnotmatch '^\[Rejoin\] PASS native pocket waiting ms=([1-9]\d{3,4})$' -or
            [int]$Matches[1] -lt 1600 -or [int]$Matches[1] -ge 15000 -or
            $waitAt -le [array]::IndexOf($server,$gap[0]) -or $waitAt -ge [array]::IndexOf($server,$stages[-1])) {
            throw 'Invalid native pocket wait duration or order.'
        }
    }
    if ($Late) {
        $gap = @($server -cmatch '\[Rejoin\] fresh process ')
        if ($gap.Count -ne 1 -or $gap[0] -cnotmatch '^\[Info\s+:Multiplayer by LionManOfGod\] \[Rejoin\] fresh process gapMs=(\d+) routes=1$' -or
            [long]$Matches[1] -lt 30000 -or [array]::IndexOf($server,$stages[4]) -ge [array]::IndexOf($server,$gap[0])) {
            throw 'Missing late route change after shared pistol release.'
        }
        if ($reader -cmatch '\[Rejoin\] Shortened four startup waits' -or
            @($reader -cmatch '^\[Rejoin\] Restored private gear count=').Count -ne 1 -or
            '[Rejoin] Restored private gear count=0 loose=0' -cnotin $reader -or
            $server -cmatch "^\[Disconnect\] Restored personal .* seed=$originalSeed( |$)") {
            throw 'Late trade requires normal startup and no duplicate private gear.'
        }
        $observed = @($reader -cmatch '^\[Rejoin\] PASS host pickup ')
        if ($observed.Count -ne [int]$HostPickup.IsPresent) {
            throw 'Unexpected, missing or repeated guest observation of host pickup.'
        }
        if ($HostPickup) {
            $gapAt = [array]::IndexOf($server,$gap[0])
            if ([array]::IndexOf($server,$stages[5]) -ge $gapAt -or [array]::IndexOf($server,$stages[6]) -le $gapAt) {
                throw 'Expected host pickup while parked and continued possession after return.'
            }
            # CombatItems IDs for M1911A1, M1911A1_7rd_Magazine and Suppressor_Magma45.
            $expected = "[Rejoin] PASS host pickup owner=$hostOwner id=$facilityId epoch=$pickupEpoch content=213773794 magazine=20441765 part=13114382"
            $observedAt = [array]::IndexOf($reader,$observed[0])
            $receipts = @($reader -cmatch '^\[Info\s+:Multiplayer by LionManOfGod\] \[Rejoin\] PASS preserved guest damage and eight drop receipts\.$')
            if ($observed[0] -cne $expected -or $receipts.Count -ne 1 -or
                $observedAt -le [array]::IndexOf($reader,'[Rejoin] Restored private gear count=0 loose=0') -or
                $observedAt -ge [array]::IndexOf($reader,$receipts[0])) {
                throw 'Guest did not confirm the held host pistol and both parts during recovery.'
            }
        }
        # The personal loadout contains a second M1911A1, separate from the traded lease.
        $sent = @($writer -cmatch '^\[Disconnect\] Sent personal pistol ')
        $personal = @($server -cmatch '^\[Disconnect\] Restored personal M1911A1 ')
        if ($sent.Count -ne 1 -or $sent[0] -cnotmatch '^\[Disconnect\] Sent personal pistol index=\d+ seed=(-?\d+)$' -or
            $Matches[1] -eq $originalSeed -or $personal.Count -ne 1 -or
            $personal[0] -cnotmatch "^\[Disconnect\] Restored personal M1911A1 seed=$($Matches[1]) chamber=[1-9]\d* rounds=3 mounts=1$") {
            throw 'Expected one loaded private pistol drop matching the original guest seed.'
        }
        $samples = $server,$writer,$reader
        foreach ($peer in 0..2) {
            $log = $logs[$peer]
            $text = $samples[$peer]
            $role = if ($peer) { 'Guest' } else { 'Host' }
            $profile = @($text -cmatch '^\[Recomp\] user data folder ')
            if ($profile.Count -ne 1 -or $profile[0] -cnotmatch "^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]Pair$role[\\/]profiles[\\/]([a-fA-F0-9-]{36})$" -or
                [guid]$Matches[1] -eq [guid]::Empty -or ([guid]$Matches[1] -eq $profileId) -ne ($peer -lt 2)) {
                throw 'Late trade requires the original guest and a fresh replacement profile.'
            }
            $summary = Get-Item -LiteralPath "$($log.FullName).summary.txt"
            $report = @(Get-Content -LiteralPath $summary.FullName -TotalCount 3)
            if ($report.Count -ne 3 -or (Split-Path -Leaf $report[0]) -cne $log.Name -or
                $report[1] -cne 'exceptions: 0 (0 distinct)' -or $report[2] -cne 'no crash' -or
                @($text -cmatch '^\[Info\s*:\s*BepInEx\] Loading \[Multiplayer by LionManOfGod 0\.1\.0\]$').Count -ne 1 -or
                @($text -cmatch '^\[PortTest\] gap coverage final: ').Count -ne 1 -or
                $text -match '^\[(?:Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\[(?:Rejoin|TradePark)\] (?:FAIL|ERROR)|^\w[\w.]*Exception:') {
                throw "Unclean late trade log or missing plugin in $($log.Name)."
            }
            if ($peer -eq 1) { $closed = $summary.LastWriteTimeUtc }
        }
        if ($logs[0].CreationTimeUtc -gt $logs[1].CreationTimeUtc -or $logs[0].LastWriteTimeUtc -le $logs[2].CreationTimeUtc -or
            $logs[1].LastWriteTimeUtc -gt $closed -or $closed -ge $logs[2].CreationTimeUtc) {
            throw 'Late trade requires one live host and two non-overlapping guests.'
        }
    }
    $extraction = '\[BuyerDraw\] PASS |\[Orders\] PASS (?:guest tube and extraction|saved guest objectives|saved guest order|blocked firearm)|' +
        '\[Tube\] (?:Shared pack |Stored guest pack |PASS (?:blocked before|held uncommitted|journaled extraction|locked guest stash|guest stash saved|reopened guest pistol|extracted purchase|saved pistol|private extraction|committed before|interrupted before))'
    if ($writer -cmatch $extraction -or (!$TradeExtract -and ($server -cmatch $extraction -or $reader -cmatch $extraction))) {
        throw 'Unexpected trade extraction evidence.'
    }
    if ($TradeExtract) {
        # ColdReturnProof already matches this complete weapon record to the reader's retained pistol.
        $privatePistol = @($writer -cmatch '^\[Rejoin\] original pistol ')
        if ($privatePistol.Count -ne 1 -or
            $privatePistol[0] -cnotmatch '^\[Rejoin\] original pistol token=[1-9]\d* content=[1-9]\d* seed=(-?[1-9]\d*) ' -or
            $Matches[1] -eq $originalSeed) {
            throw 'Expected a private pistol distinct from the purchase.'
        }
        $releasedEpoch = $storedEpoch + 1
        $hostProof = @(
            $stages[-1]
            "[BuyerDraw] PASS drawn owner=$buyer seed=$originalSeed id=$facilityId epoch=$storedEpoch fingerprint=$originalHash"
            "[BuyerDraw] PASS released owner=0 seed=$originalSeed id=$facilityId epoch=$releasedEpoch fingerprint=$originalHash"
            "[Tube] Shared pack $facilityId stored=True"
            if ($PendingExtraction) {
                "[Tube] PASS journaled extraction before replacement id=$facilityId seed=$originalSeed"
            } else {
                if ($BeforeCredit) { '[Orders] PASS blocked firearm remained at 0/3' }
                '[Tube] PASS locked guest stash left extraction uncommitted.'
                if ($BlockedTube) {
                    "[Tube] PASS held uncommitted purchase id=$facilityId seed=$originalSeed"
                } else {
                    '[Tube] PASS guest stash saved after retry.'
                }
                if ($CheckObjectives) { '[Orders] PASS saved guest objectives tube=3 extraction=3' }
                if (!$BeforeCredit -and !$BlockedTube) {
                    if ($ArmsOrder) { '[Orders] PASS saved guest order firearms=1/3' }
                    '[Orders] PASS guest tube and extraction objectives parts=3'
                }
            }
            if ($BlockedTube) {
                "[Tube] PASS blocked before acknowledgement id=$facilityId seed=$originalSeed"
            } elseif ($InterruptExtract) {
                "[Tube] PASS committed before acknowledgement id=$facilityId seed=$originalSeed"
            } else {
                "[Tube] PASS reopened guest pistol id=$facilityId parts=3"
                "[Tube] PASS extracted purchase id=$facilityId seed=$originalSeed container=unchanged"
                "[Tube] PASS private extraction id=$facilityId added=0"
            }
        )
        $guestProof = @(
            "[BuyerDraw] PASS pocket id=$facilityId epoch=$storedEpoch"
            "[BuyerDraw] PASS drawn id=$facilityId epoch=$storedEpoch"
            "[BuyerDraw] PASS released id=$facilityId epoch=$releasedEpoch"
            "[Tube] Stored guest pack $facilityId"
            if ($InterruptExtract) {
                "[Tube] PASS interrupted before acknowledgement id=$facilityId"
            } else {
                "[Tube] PASS saved pistol id=$facilityId parts=3"
                "[Tube] PASS private extraction id=$facilityId added=1"
            }
        )
        $hostEvents = @($server -cmatch ($extraction + '|^\[TradePark\] PASS returned owner='))
        $guestEvents = @($reader -cmatch $extraction)
        if ($Late -or $DelayConfirmation -or $hostEvents.Count -ne $hostProof.Count -or $guestEvents.Count -ne $guestProof.Count -or
            (Compare-Object $hostProof $hostEvents -CaseSensitive -SyncWindow 0) -or
            (Compare-Object $guestProof $guestEvents -CaseSensitive -SyncWindow 0)) {
            throw 'Invalid purchased pistol draw, release or extraction retry evidence.'
        }
        if ($InterruptExtract) {
            $completed = '\[Rejoin\] PASS live facility tracking resumed\.'
            if ($server -cmatch $completed -or $reader -cmatch $completed) {
                throw 'Interrupted extraction unexpectedly completed.'
            }
            # The watcher writes stopped only after the exact disposable host exits.
            $after = $logs[2].CreationTimeUtc
            foreach ($step in 'committed','stopped') {
                $path = "$project/build/lab/interrupt-$profileId/$step"
                if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing interruption proof $step." }
                $file = Get-Item -LiteralPath $path
                if ($file.LastWriteTimeUtc -lt $after -or $file.LastWriteTimeUtc -gt $logs[2].LastWriteTimeUtc -or
                    [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($file.FullName)) -cne $profileId.ToString('D')) {
                    throw "Stale or mismatched interruption proof $step."
                }
                $after = $file.LastWriteTimeUtc
            }
        }
        $accountProof = @{}
        if ($BlockedTube) { $accountProof.BlockedTube = $true }
        if ($BeforeCredit -or $BlockedTube) {
            if ($reader -cmatch '^\[Tube\] Kept ' -or $server -cmatch 'Progress increased for FacilityItemExtracted') {
                throw 'Premature guest extraction credit before account confirmation.'
            }
        }
        $paid = @($server -cmatch '^\[Orders\] Full payout')
        if ($paid.Count -notin 1,2 -or $paid[-1] -cne '[Orders] Full payout players=2 items=0 money=0 XP=25') {
            throw 'Unexpected facility payout.'
        }
        $accountProof.TutorialRecipients = 0
        if ($paid.Count -eq 2) {
            if ($paid[0] -cnotmatch '^\[Orders\] Full payout players=([12]) items=0 money=0 XP=25$') { throw 'Unexpected tutorial payout.' }
            $accountProof.TutorialRecipients = [int]$Matches[1]
        }
        & "$PSScriptRoot/VerifyRestartAccounts.ps1" @accountProof -Profile $profileId -TradePark -TradeExtract -TradeSeed ([int]$originalSeed) -PendingExtraction:$PendingExtraction
        if ($null -ne $TradeResult) {
            $TradeResult.Profile = $profileId
            $TradeResult.TradeSeed = [int]$originalSeed
            if ($PendingExtraction) { $TradeResult.PendingExtraction = $true }
            if ($CheckObjectives) { $TradeResult.CheckObjectives = $true }
            if ($ArmsOrder) { $TradeResult.ArmsOrder = $true }
            if ($BeforeCredit) { $TradeResult.BeforeCredit = $true }
            if ($BlockedTube) { $TradeResult.BlockedTube = $true }
            $TradeResult.TutorialRecipients = $accountProof.TutorialRecipients
        }
        $suffix = if ($PendingExtraction) { ' -PendingExtraction' } elseif ($CheckObjectives) { ' -CheckObjectives' } elseif ($ArmsOrder) { ' -ArmsOrder' } else { '' }
        if ($BeforeCredit) { $suffix += " -BeforeCredit" }
        if ($BlockedTube) { $suffix += " -BlockedTube" }
        $suffix += " -TutorialRecipients $($accountProof.TutorialRecipients)"
        Write-Host "Reopen twice with ./tests/ReopenTrade.ps1 -Profile $profileId -TradeSeed $originalSeed$suffix"
    } else {
        & "$PSScriptRoot/VerifyRestartAccounts.ps1" -Profile $profileId -TradePark
    }
    Write-Host "PASS traded pistol seed=$originalSeed survived locked withdrawal, travel, parking and fresh return."
}

$verifyOnly = $PSBoundParameters.ContainsKey('VerifySince')
$restart = {
$previous = @{}
try {
    foreach ($name in $variables.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        if (($RescueRelease -or $TradeHand) -and $null -eq $variables[$name]) {
            [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
        } else { [Environment]::SetEnvironmentVariable($name, $variables[$name]) }
    }
    if ($verifyOnly) {
        $started = $VerifySince
    } else {
        $started = Get-Date
        $original = [guid]::NewGuid()
        if ($InterruptExtract) {
            & "$PSScriptRoot/InterruptTrade.ps1" -Profile $original
        } elseif ($RescueRelease) {
            $plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
            try {
                & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle -Session $original
            } finally { $plugin.Dispose() }
        } else {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $original
        }
    }
    $logs = @()
    foreach ($role in @('Host','Guest')) {
        $sessions = @(Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" |
            Where-Object { $_.CreationTime -ge $started -and (!$VerifyUntil -or $_.CreationTime -lt $VerifyUntil) } | Sort-Object CreationTime)
        if ($RejectedLayout -and $role -eq 'Guest') {
            if (!$Downed -or $sessions.Count -ne 3 -or $sessions[1].Name -cne $RejectedLayout -or
                !(Select-String -LiteralPath $sessions[1].FullName -SimpleMatch '[Rejoin] PASS refused layout ' -Quiet)) {
                throw 'Unexpected rejected guest.'
            }
            $sessions = $sessions[0,2]
        }
        if ($sessions.Count -ne $(if ($role -eq 'Host') { 1 } else { 2 })) {
            throw "Unexpected $role process count."
        }
        $logs += $sessions
    }
    if ($InterruptExtract) { & "$PSScriptRoot/ColdReturnProof.ps1" -Logs $logs -ShortSlides -Interrupted }
    elseif ($ColdReturn) { & "$PSScriptRoot/ColdReturnProof.ps1" -Logs $logs -ShortSlides:$ShortSlides }
    elseif ($RescueRelease -and $VerifyDrops) { & "$PSScriptRoot/ColdReturnProof.ps1" -Logs $logs -Late }
    if ($RescueRelease) {
        $argsProof = @{ Logs = $logs; Late = $VerifyDrops.IsPresent; Departure = $RescueDeparture.IsPresent }
        if (!$verifyOnly) { $argsProof.Profile = $original }
        & "$PSScriptRoot/VerifyColdRescue.ps1" @argsProof
    }
    if ($TradeHand) {
        $proof = @{ Logs = $logs }
        if (!$verifyOnly) { $proof.Profile = $original }
        [guid]$handProfile = & "$PSScriptRoot/VerifyHandReturn.ps1" @proof
        # The timed tutorial may finish before or after the buyer joins, or stay unfinished.
        # Require both account files to match the payouts observed on the host.
        $paid = @(Get-Content -LiteralPath $logs[0].FullName | Where-Object { $_ -cmatch '^\[Orders\] Full payout' })
        if ($paid.Count -notin 1,2 -or $paid[-1] -cne '[Orders] Full payout players=2 items=0 money=0 XP=25') {
            throw 'Missing facility payout or unexpected extra awards.'
        }
        $recipients = 0
        if ($paid.Count -eq 2) {
            if ($paid[0] -cnotmatch '^\[Orders\] Full payout players=([12]) items=0 money=0 XP=25$') { throw 'Unexpected tutorial payout.' }
            $recipients = [int]$Matches[1]
        }
        & "$PSScriptRoot/VerifyRestartAccounts.ps1" -Profile $handProfile -TradePark -TutorialRecipients $recipients
    }
    if ($TradePark) { Assert-ParkedTrade $logs -Late:$VerifyDrops -HostPickup:$HostPickup -DelayConfirmation:$DelayConfirmation -TradeExtract:$TradeExtract -InterruptExtract:$InterruptExtract -PendingExtraction:$PendingExtraction -CheckObjectives:$CheckObjectives -ArmsOrder:$ArmsOrder -BeforeCredit:$BeforeCredit -BlockedTube:$BlockedTube -TradeResult $TradeResult }
    $required = @(
        'Reconnected to standing avatar.',
        '[Rejoin] PASS quitting original guest.',
        '[Rejoin] PASS preserved guest damage and eight drop receipts.'
    )
    if ($Downed) {
        $required[0] = 'Reconnected to downed avatar.'
        $park = @(Select-String -LiteralPath $logs[0].FullName -Pattern '\[Rejoin\] Downed original guest before parking stage=1 owner=([1-9]\d*)$')
        if ($park.Count -ne 1) { throw 'Missing original guest fall.' }
        $owner = $park[0].Matches[0].Groups[1].Value
        $proofs = foreach ($index in 0,2) {
            $matchesFound = @(Select-String -LiteralPath $logs[$index].FullName -SimpleMatch '[Rejoin] Verified downed state ')
            if ($matchesFound.Count -ne 1 -or $matchesFound[0].Line -cnotmatch
                "\[Rejoin\] Verified downed state owner=$owner tokens=([1-9]\d*(?:,[1-9]\d*){7}) orders=([1-9]\d*/[1-9]\d*/[A-F0-9]{64}) actors=([0-9,TrueFals/]+)$") {
                throw 'Missing downed guest state proof.'
            }
            $gear,$board,$roster = $Matches[1],$Matches[2],$Matches[3]
            $actors = @($roster -split ',')
            if (@($gear.Split(',') | Sort-Object -Unique).Count -ne 8 -or
                $actors -cnotmatch '^[1-9]\d*/[1-9]\d*/\d+/\d+/(True|False)/\d+/\d+$' -or
                @($actors | ForEach-Object { $_.Split('/')[0] } | Sort-Object -Unique).Count -ne $actors.Count) {
                throw 'Invalid gear or actor roster after downed return.'
            }
            "$gear $board $roster"
        }
        if ($proofs[0] -cne $proofs[1]) { throw 'Changed equipment, objectives or enemies after downed return.' }
        Write-Host "PASS matched $($actors.Count) enemies, eight gear tokens and $($board.Split('/')[1]) objectives while input stayed blocked."
        $reader = Get-Content -LiteralPath $logs[2].FullName
        $health = @($reader -cmatch 'Applied host health revision ')
        if ($health.Count -ne 1 -or $health[0] -cnotmatch 'Applied host health revision [1-9]\d*: 0 \(Down\)$' -or
            !($reader -cmatch '^\[Fall\] A body with ') -or
            @($reader -cmatch '\[Rejoin\] PASS downed return ').Count -ne 1) {
            throw 'Expected a downed body and no standing health on return.'
        }
        $required[2] = "[Rejoin] PASS downed return stage=1 owner=$owner health=0 actions=False drops=8"
    }
    if ($Stacks -or $HandStacks) { $required[2] = '[Rejoin] PASS preserved guest damage and twelve drop receipts.' }
    if ($KeepEquipment -or $ColdReturn) { $required[2] = '[Rejoin] PASS preserved guest damage and retained equipment.' }
    for ($i=0; $i -lt $logs.Count; $i++) {
        if (!(Select-String -LiteralPath $logs[$i].FullName -SimpleMatch $required[$i] -Quiet)) {
            throw "Missing $($required[$i]) in $($logs[$i].Name)"
        }
    }
    if ($PaidKit) {
        $server = Get-Content -LiteralPath $logs[0].FullName
        $writer = Get-Content -LiteralPath $logs[1].FullName
        $reader = Get-Content -LiteralPath $logs[2].FullName
        $accounts = @(Get-ChildItem -LiteralPath "$project/build/lab/PairHost/profiles/$original/coop/slot-1/guests" -Filter '*.account' -File)
        if ($accounts.Count -ne 1 -or [BitConverter]::ToInt32([IO.File]::ReadAllBytes($accounts[0].FullName),20) -ne 2000 -or
            @($server -cmatch '^\[Loadout\] Guest entered with paid kit ').Count -ne 1 -or
            !($server -cmatch '^\[Loadout\] Guest entered with paid kit [0-9A-F]{8}\. Balance=2000$') -or
            !($writer -cmatch '^\[Loadout\] PASS guest reserved 2000 of 4000 for FLoadout_3_Noisemaker$') -or
            @($writer -cmatch '^\[Loadout\] PASS guest started with [1-9]\d* items of FLoadout_3_Noisemaker$').Count -ne 1 -or
            ($reader -cmatch '^\[Loadout\] (PASS guest (reserved|started)|Selected )') -or
            @($reader -cmatch '^\[Loadout\] PASS returning player spawned without a second kit\.$').Count -ne 1) {
            throw 'Paid guest restart did not prove a single starting kit and a single debit.'
        }
        Write-Host 'PASS one paid guest kit and one saved debit across process replacement.'
    }
    $targetProof = if ($Downed) { 'PASS downed guest excluded after reconnect.' } else { 'PASS only a fresh sighting targets the reconnected guest.' }
    foreach ($proof in 'PASS parked guest excluded from threat memory.', $targetProof) {
        if (!(Select-String -LiteralPath $logs[0].FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
    }
    if ($VerifyDrops) {
        $visuals = @(Select-String -LiteralPath $logs[0].FullName -Pattern '^\[Look\] PASS destroyed ([1-9]\d*) dropped avatar objects\.$')
        if ($visuals.Count -ne 1 -or
            !(Select-String -LiteralPath $logs[0].FullName -SimpleMatch '[Look] PASS no dropped gear after two appearance passes' -Quiet)) {
            throw 'Missing visual cleanup proof for transferred gear.'
        }
        Write-Host "PASS destroyed $($visuals[0].Matches[0].Groups[1].Value) dropped avatar objects and kept their slots clear."
    }
    if ($ParkedReward) {
        $totals = ' (cash=\d+ xp=\d+ meat=\d+ metal=\d+ mustard=\d+)'
        $paid = @(Select-String -LiteralPath $logs[0].FullName -Pattern ('PASS parked reward' + $totals))
        $resumed = @(Select-String -LiteralPath $logs[2].FullName -Pattern ('PASS resumed reward' + $totals))
        if ($paid.Count -ne 1 -or $resumed.Count -ne 1 -or
            $paid[0].Matches[0].Groups[1].Value -ne $resumed[0].Matches[0].Groups[1].Value) {
            throw 'Rejoined guest reward differs from the parked account.'
        }
        Write-Host 'PASS rejoined guest received the full parked reward once.'
    }
    if ($PrivateGrid) {
        $parked = @(Select-String -LiteralPath $logs[1].FullName -Pattern '\[Tube\] PASS parked private pistol id=(\d+)')
        $returned = @(Select-String -LiteralPath $logs[0].FullName -Pattern '\[Tube\] PASS restarted guest returned original loaded pistol id=(\d+)')
        if ($parked.Count -ne 1 -or $returned.Count -ne 1 -or
            $parked[0].Matches[0].Groups[1].Value -ne $returned[0].Matches[0].Groups[1].Value) {
            throw 'Private pistol identity changed during restart.'
        }
        Write-Host 'PASS private extractor returned original loaded pistol on guest restart.'
    }
    $first = $null
    $layouts = foreach ($log in $logs) {
        if ($SecondFacility -and (Select-String -LiteralPath $log.FullName -SimpleMatch 'at Footlong.FacilitySpawnRoom.WaitAndGiveEquipment' -Quiet)) {
            throw "Starter equipment was still loading during travel in $log"
        }
        $matchesInLog = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Campaign\] Generated seed=')
        $count = if ($SecondFacility -and $log.FullName -ne $logs[2].FullName) { 2 } else { 1 }
        if ($matchesInLog.Count -ne $count) { throw "Unexpected facility generation in $log" }
        if ($count -eq 2) {
            if (!$first) { $first = $matchesInLog[0].Line }
            if ($matchesInLog[0].Line -ne $first -or $matchesInLog[1].Line -eq $first) {
                throw 'Peers did not travel together to a distinct second facility.'
            }
        }
        $matchesInLog[-1].Line
    }
    if ($HandStacks) {
        foreach ($peer in $logs[0..1]) {
            $rows = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[TravelHand\] stage=([01]) side=([01]) members=(-?\d+,-?\d+)$')
            if ($rows.Count -ne 4) { throw "Missing hand stacks in $peer" }
            foreach ($stage in 0,1) {
                if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch "[TravelHand] PASS remote meshes on both hands stage=$stage" -Quiet)) {
                    throw "Missing remote hand meshes on stage $stage in $peer"
                }
            }
            foreach ($side in 0,1) {
                $start = $rows[$side].Matches[0].Groups
                $end = $rows[$side+2].Matches[0].Groups
                if ($start[1].Value -ne '0' -or $end[1].Value -ne '1' -or $start[2].Value -ne "$side" -or
                    $end[2].Value -ne "$side" -or $start[3].Value -ne $end[3].Value) {
                    throw "Hand $side stack changed during travel in $peer"
                }
            }
        }
        Write-Host 'PASS both players retained each stack in its original hand.'
    }
    if ($SecondFacility -and $Stacks) {
        foreach ($peer in $logs[0..1]) {
            $rows = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[TravelStack\] stage=([01]) (carrier=[34] seed=-?\d+ members=-?\d+,-?\d+)$')
            if ($rows.Count -ne 4) { throw "Missing travel stacks in $peer" }
            foreach ($i in 0,1) {
                $start = $rows[$i].Matches[0].Groups
                $end = $rows[$i+2].Matches[0].Groups
                if ($start[1].Value -ne '0' -or $end[1].Value -ne '1' -or $start[2].Value -ne $end[2].Value) {
                    throw "Stack changed during travel in $peer"
                }
            }
        }
        if (!$KeepEquipment -and !(Select-String -LiteralPath $logs[0].FullName -SimpleMatch '[TravelStack] PASS single receipt preserved the other backpack coin.' -Quiet)) {
            throw 'Missing partial cleanup proof.'
        }
        Write-Host 'PASS both players carried their original belt and backpack stacks to the second facility.'
    }
    if ($SecondFacility -and @(Select-String -LiteralPath $logs[1].FullName -SimpleMatch 'Saved guest return ticket.').Count -ne 2) {
        throw 'Guest failed to replace the original ticket.'
    }
    if (@($layouts | Sort-Object -Unique).Count -ne 1) { throw 'Restart generated a different level.' }
    $drops = @(Select-String -LiteralPath $logs[0].FullName -Pattern '^\[Disconnect\] (Restored personal|Dropped wearable).* seed=(-?\d+)')
    if ($EarlyReturn) {
        $gap = @(Select-String -LiteralPath $logs[0].FullName -Pattern 'PASS early same-route return gapMs=(\d+)')
        $parks = @(Select-String -LiteralPath $logs[0].FullName -SimpleMatch 'Keeping disconnected avatar in level.')
        $anchor = @(Select-String -LiteralPath $logs[1].FullName -SimpleMatch 'PASS early anchor restored with damage and no drops.')
        if ($gap.Count -ne 1 -or $anchor.Count -ne 1 -or $parks.Count -ne 2 -or
            $parks[0].LineNumber -ge $gap[0].LineNumber -or $gap[0].LineNumber -ge $parks[1].LineNumber -or
            !$drops.Count -or $drops[0].LineNumber -le $parks[1].LineNumber) {
            throw 'Expected two outages with transfers only after the second parking.'
        }
        foreach ($proof in 'PASS parked guest excluded from threat memory.', 'PASS only a fresh sighting targets the reconnected guest.') {
            if (@(Select-String -LiteralPath $logs[0].FullName -SimpleMatch $proof).Count -ne 2) {
                throw "Expected both outages to pass $proof"
            }
        }
        $identity = 'token=(\d+) seed=(-?\d+) hands=(\d+) health=([\d.,]+)'
        $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern ("^\[EarlyReturn\] before " + $identity + '$'))
        $after = @(Select-String -LiteralPath $logs[1].FullName -Pattern ("^\[EarlyReturn\] PASS retained " + $identity + ' rounds=3 mounts=1$'))
        if ($before.Count -ne 1 -or $after.Count -ne 1 -or $before[0].LineNumber -ge $after[0].LineNumber -or
            ($before[0].Matches[0].Groups[1..4].Value -join '/') -ne ($after[0].Matches[0].Groups[1..4].Value -join '/')) {
            throw 'Early return changed the native guest pistol or its holder.'
        }
        $seed = $before[0].Matches[0].Groups[2].Value
        if (@($drops.Line -match "Restored personal M1911A1 seed=$seed chamber=[1-9]\d* rounds=3 mounts=1$").Count -ne 1) {
            throw "Expected exactly one late drop of the original loaded pistol $seed."
        }
        $ms = [long]$gap[0].Matches[0].Groups[1].Value
        if ($ms -lt 7500 -or $ms -ge 30000) { throw "Unexpected host gap of $ms ms." }
        Write-Host "PASS early return after $ms ms before full restart and equipment drops."
    }
    if ($OfflineHost -and !$verifyOnly) {
        $profiles = "$project/build/lab/PairGuest/profiles"
        $fresh = [guid]::NewGuid()
        $dest = New-Item -ItemType Directory -Path "$profiles/$fresh"
        Copy-Item -LiteralPath "$profiles/$original/coop" -Destination $dest.FullName -Recurse
        $env:RETUBED_COOP_TRIAL_REJOIN = 'offline'
        $env:RETUBED_COOP_TRIAL_MENU = '1'
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -HostAddress '127.0.0.1' -Session $fresh
    }
    if ($KeepEquipment -or $ColdReturn) {
        if ($drops.Count) { throw 'Retained equipment also dropped in the world.' }
        if ($HandStacks) {
            $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern '^\[Stack\] \S+ seed=(-?\d+) offline=False simple=True')
            $after = @(Select-String -LiteralPath $logs[2].FullName -Pattern '^\[Rejoin\] Hand pickup seed=(-?\d+) token=(\d+)')
            if ($before.Count -ne 4 -or $after.Count -ne 4) { throw 'Missing hand pickups.' }
            foreach ($coin in $before) {
                $seed = $coin.Matches[0].Groups[1].Value
                if (@($after | Where-Object { $_.Matches[0].Groups[1].Value -eq $seed }).Count -ne 1) {
                    throw "Wrong hand pickup count for $seed"
                }
            }
            Write-Host 'PASS four original handheld coins returned as nearby pickups.'
        }
        if ($Stacks) {
            $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern '^\[Stack\] \S+ seed=(-?\d+) offline=False simple=True')
            $after = @(Select-String -LiteralPath $logs[2].FullName -Pattern '^\[Rejoin\] Stack seed=(-?\d+) carrier=([234]) grid=(True|False)')
            if ($before.Count -ne 4 -or $after.Count -ne 4) { throw 'Missing stack members.' }
            for ($i=0; $i -lt 4; $i++) {
                $seed = $before[$i].Matches[0].Groups[1].Value
                $match = @($after | Where-Object { $_.Matches[0].Groups[1].Value -eq $seed })
                if ($match.Count -ne 1 -or ($match[0].Matches[0].Groups[2].Value -eq '4') -ne ($i -ge 2) -or
                    [bool]::Parse($match[0].Matches[0].Groups[3].Value) -ne ($i -ge 2)) { throw "Incorrect placement of $seed" }
            }
            Write-Host 'PASS two intact native stacks with all four original seeds.'
        }
        Write-Host 'PASS live guest restart with retained equipment and no host drops.'
        return
    }
    if ($Stacks -or $HandStacks) {
        $before = @(Select-String -LiteralPath $logs[1].FullName -Pattern '^\[Stack\] \S+ seed=(-?\d+) offline=False simple=True')
        $seeds = @($drops | ForEach-Object { $_.Matches[0].Groups[2].Value })
        if ($before.Count -ne 4 -or $drops.Count -ne 12 -or @($seeds | Sort-Object -Unique).Count -ne 12 -or
            !(Select-String -LiteralPath $logs[2].FullName -SimpleMatch '[Rejoin] Restored private gear count=0 loose=0' -Quiet)) {
            throw 'Expected twelve distinct drops and no retained gear.'
        }
        foreach ($member in $before) {
            if ($member.Matches[0].Groups[1].Value -notin $seeds) { throw 'Missing stack member.' }
        }
        Write-Host 'PASS all four stack members among twelve drops, no restored duplicates.'
        return
    }
    if ($drops.Count -ne 8 -or @($drops | ForEach-Object { $_.Matches[0].Groups[2].Value } | Sort-Object -Unique).Count -ne 8) {
        throw 'Expected eight distinct host drops.'
    }
    Write-Host 'PASS live host, original guest, restarted guest, identical facility and eight distinct host drops.'
} finally {
    foreach ($name in $previous.Keys) {
        # Passing $null through a string parameter can leave an empty variable in PowerShell 7.
        if ($null -eq $previous[$name]) { [Environment]::SetEnvironmentVariable($name, [NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    }
}
}

# Replays must work without an installation, game DLL or access to solo files.
if ($verifyOnly) { & $restart; return }
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT) {
    $custom = (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path
    if ($RescueRelease -and $custom -ne $install) { throw 'Cold rescue requires the game beside ModDev.' }
    $install = $custom
}
. "$PSScriptRoot/SoloGuard.ps1"
$roots = @(Get-SoloRoots -InstallRoot $install)
Invoke-SoloGuard -Roots $roots -Action $restart
