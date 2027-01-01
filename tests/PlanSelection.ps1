# Exercise plan selection without running any of the listed commands.
$ErrorActionPreference = 'Stop'
function Get-SelectedPlanNames {
    param([string[]]$Work, [string[]]$Group, [switch]$Related, [string[]]$Tier)
    $rows = @(& "$PSScriptRoot/PlanChecks.ps1" @PSBoundParameters 6>$null)
    if ('Local checks' -notin $rows.Session) { throw 'Missing common local checks' }
    if ($rows.Count -ne @($rows.Session | Sort-Object -Unique).Count) { throw 'Duplicate session names' }
    $rows.Session
}

$campaign = Get-SelectedPlanNames -Group Campaign
$gate = Get-SelectedPlanNames -Work Campaign
if (Compare-Object $campaign (Get-SelectedPlanNames -Work C1,C2,C3,C5)) { throw 'Wrong campaign group' }
if ('Campaign continuity' -notin $campaign -or 'Campaign continuity' -in $gate) { throw 'Campaign group and release gate overlap incorrectly' }
foreach ($route in 'Direct internet','Relayed internet') {
    if ($route -notin $gate -or $route -in $campaign) { throw "Wrong release selection for $route" }
}

$combined = Get-SelectedPlanNames -Group Campaign -Work Distribution,VR
foreach ($consumer in 'Repeat rewards','LAN headsets') {
    if ($consumer -notin $combined -or 'Clean installation' -notin $combined -or
        $combined.IndexOf('Clean installation') -gt $combined.IndexOf($consumer)) { throw "Missing installation baseline before $consumer" }
}
if ($combined.IndexOf('Campaign continuity') -gt $combined.IndexOf('Repeat rewards')) { throw 'Campaign fixture selected too late' }
$full = Get-SelectedPlanNames
# Check tiers against the public work IDs, preserving session order and setup.
$byTier = @{
    P0 = 'C1','C2','C3','C4','C5','G1','G2','G3','G4','N1'
    P1 = 'N2','N3','N4','V1','S1','E1','A1'
    P2 = 'VR','Campaign','Load','Distribution'
}
foreach ($expanded in $false,$true) {
    foreach ($priority in $byTier.Keys) {
        $actual = Get-SelectedPlanNames -Tier $priority -Related:$expanded
        $expected = Get-SelectedPlanNames -Work $byTier[$priority] -Related:$expanded
        if (Compare-Object $expected $actual -SyncWindow 0) { throw "Wrong $priority selection with Related=$expanded" }
    }
    $mixed = Get-SelectedPlanNames -Tier p1,P2,P1 -Group Transactions -Work E1,G1 -Related:$expanded
    $explicitIds = $byTier.P1 + $byTier.P2 + @('C4','G1')
    if (Compare-Object (Get-SelectedPlanNames -Work $explicitIds -Related:$expanded) $mixed -SyncWindow 0) {
        throw 'Wrong union of tiers, groups and work IDs.'
    }
}
$allTiers = Get-SelectedPlanNames -Tier P0,P1,P2
if ('Parked trade' -notin $allTiers -or 'Store recovery' -in $allTiers -or
    'Campaign continuity' -in (Get-SelectedPlanNames -Tier P2)) {
    throw 'Focused tiers lost first-check or release-gate semantics.'
}
if (Compare-Object $full (Get-SelectedPlanNames -Tier P0,P1,P2 -Related) -SyncWindow 0) {
    throw 'All tiers with related checks must match the full plan in order.'
}
$invalidTierRejected = $false
try { $null = Get-SelectedPlanNames -Tier P0,P3 }
catch {
    if ($_.FullyQualifiedErrorId -notlike 'ParameterArgumentValidationError*') { throw }
    $invalidTierRejected = $true
}
if (!$invalidTierRejected) { throw 'Accepted an unknown tier.' }
foreach ($selection in @(@{},@{Work='S1'},@{Work='G2';Related=$true},@{Work='N3';Related=$true})) {
    $range = @(& "$PSScriptRoot/PlanChecks.ps1" @selection 6>$null | Where-Object Session -eq 'Range checks')
    $runs = @([regex]::Matches(($range.Action -join ' '),'\./tests/(?:SmallRange|CheckRangeDuo)\.ps1(?: -\w+)*') |
        ForEach-Object Value)
    $expected = './tests/SmallRange.ps1 -Moving -ResetScore -Handback','./tests/CheckRangeDuo.ps1','./tests/CheckRangeDuo.ps1 -Reverse'
    if ($range.Count -ne 1 -or ($runs -join '|') -cne ($expected -join '|')) {
        throw 'Expected one combined small range pair and both large range kit directions.'
    }
}
$stock = Get-SelectedPlanNames -Work E1
if ('Vending stock' -notin $stock -or 'Shuffled campaign' -in $stock) { throw 'Keep focused stock trial short.' }
foreach ($plan in @(@{Work='C1','E1'},@{Tier='P0','P1'},@{})) {
    $batch = @(& "$PSScriptRoot/PlanChecks.ps1" @plan 6>$null)
    $combinedRun = @($batch | Where-Object Session -eq 'Shuffled campaign')
    if ('Vending stock' -in $batch.Session -or $combinedRun.Count -ne 1 -or
        $combinedRun[0].Action -notlike './tests/FullCampaign.ps1 -FacilityShuffle -VendoReplacement -AutoGrid *GRID_LATE_DRAW=1*TRIAL_DRONE=1*' -or
        !$combinedRun[0].Evidence.Contains('physical removal') -or
        'E1' -notin $combinedRun[0].First.Split(' ')) { throw 'Missing shared vending proof.' }
}
$restartPlan = @(& "$PSScriptRoot/PlanChecks.ps1" -Work N1 -Related 6>$null)
foreach ($option in '-CompletedProfile <guid> -InfectedStarter Guest','-CompletedProfile <guid> -SecondFacility -InfectedStarter Host') {
    if (@($restartPlan | Where-Object { $_.Action.Contains($option) }).Count -ne 1) {
        throw "Expected one shuffled restart for $option"
    }
}
foreach ($id in 'N1','N4') {
    if ('Active host silence' -in (Get-SelectedPlanNames -Work $id) -or
        'Active host silence' -notin (Get-SelectedPlanNames -Work $id -Related)) { throw "Wrong host outage selection for $id" }
}
if ('Active host silence' -in (Get-SelectedPlanNames -Work G1 -Related) -or
    @(& "$PSScriptRoot/PlanChecks.ps1" -Work N1,N4 -Related 6>$null |
        Where-Object { $_.Action.Contains('./tests/CheckLostHost.ps1') }).Count -ne 1) {
    throw 'Expected one independent active host outage.'
}
$hand = 'Shared hand return'
foreach ($id in 'G1','G2','N1','C4','E1') {
    if ($hand -notin (Get-SelectedPlanNames -Work $id -Related)) { throw "Missing shared hand return for $id" }
}
if ($hand -in $allTiers -or $hand -in (Get-SelectedPlanNames -Work N4 -Related)) {
    throw 'Shared hand return must stay independent of focused checks and host silence.'
}
$recovery = @(& "$PSScriptRoot/PlanChecks.ps1" -Group Recovery,Transactions -Work N4,G2 -Related 6>$null)
foreach ($test in 'CheckHandReturn','CheckLostHost') {
    if (@($recovery | Where-Object { $_.Action.Contains("./tests/$test.ps1") }).Count -ne 1) {
        throw "Expected a single $test in combined recovery coverage."
    }
}
$source = 'Campaign continuity'
$shuffle = 'Shuffled campaign'
foreach ($consumer in 'Repeated hand recovery','Keycard shortcut','Repeat rewards','Shuffled recovery') {
    if ($source -notin $full -or $consumer -notin $full -or $full.IndexOf($source) -gt $full.IndexOf($consumer)) {
        throw "Missing shared victory before $consumer"
    }
}
if ($shuffle -notin $campaign -or $source -in $gate -or $shuffle -in $gate -or
    $source -in (Get-SelectedPlanNames -Group Recovery)) { throw 'Wrong full campaign scope' }
$profile = [guid]::NewGuid()
foreach ($selection in @(@{Work='C5'},@{Work='N1';Related=$true})) {
    $needed = @(& "$PSScriptRoot/PlanChecks.ps1" @selection 6>$null)
    $reuse = @(& "$PSScriptRoot/PlanChecks.ps1" @selection -CompletedProfile $profile 6>$null)
    if (@($needed.Session -eq $source).Count -ne 1 -or $shuffle -in $needed.Session -or
        @($needed.Action -match 'FullCampaign\.ps1').Count -ne 1 -or
        $source -in $reuse.Session -or (Compare-Object @($needed.Session -ne $source) $reuse.Session -SyncWindow 0)) {
        throw "Unexpected victory setup for $($selection.Work)"
    }
    $consumers = if ($selection.Work -eq 'C5') { 'Repeat rewards' } else { 'Repeated hand recovery','Shuffled recovery' }
    foreach ($consumer in $consumers) {
        $row = @($reuse | Where-Object Session -eq $consumer)
        if ($row.Count -ne 1 -or !$row[0].Action.Contains("-CompletedProfile $profile") -or
            ($consumer -eq 'Repeated hand recovery' -and !$row[0].Action.Contains("./tests/RepeatHands.ps1 -CompletedProfile $profile -InfectedStarter Guest")) -or
            $needed.Session.IndexOf($source) -gt $needed.Session.IndexOf($consumer)) {
            throw "Incorrect shared victory handling for $consumer"
        }
    }
}
$standalone = @(& "$PSScriptRoot/PlanChecks.ps1" -Work C1 6>$null | Where-Object Session -eq $shuffle)
if ($standalone.Count -ne 1 -or !$standalone[0].Action.StartsWith('./tests/FullCampaign.ps1 -FacilityShuffle -AutoGrid ')) {
    throw 'Standalone shuffled campaign must check paired actor counts.'
}
# Adding economy coverage replaces the supplied victory and folds stock into the shuffled run.
$prior = @(& "$PSScriptRoot/PlanChecks.ps1" -Work N1 -Related -CompletedProfile $profile 6>$null)
$wider = @(& "$PSScriptRoot/PlanChecks.ps1" -Work N1,E1 -Related -CompletedProfile $profile 6>$null)
if ($source -in $prior.Session -or @($wider.Session -eq $source).Count -ne 1 -or ($wider.Action -match "$profile") -or
    'Vending stock' -in $wider.Session -or
    @($wider | Where-Object { $_.Session -eq $shuffle -and $_.Action.Contains('-VendoReplacement -AutoGrid') }).Count -ne 1) {
    throw 'Expected a fresh victory and combined stock check when widening recovery coverage.'
}
foreach ($old in $prior) {
    $retained = @($wider | Where-Object Session -eq $old.Session)
    if ($retained.Count -ne 1 -or $retained[0].Evidence -cne $old.Evidence -or
        $retained[0].Action -cne $old.Action.Replace("-CompletedProfile $profile",'-CompletedProfile <guid>')) {
        throw "Lost recovery coverage for $($old.Session)"
    }
}
$explicit = @(& "$PSScriptRoot/PlanChecks.ps1" -Work C3,C5 -Related -CompletedProfile $profile 6>$null)
if (@($explicit.Session -eq $source).Count -ne 1 -or @($explicit.Session -eq $shuffle).Count -ne 1 -or
    ($explicit.Action -match "$profile") -or
    @($explicit.Action -match 'RepeatCampaign\.ps1 -CompletedProfile <guid> -Shortcut').Count -ne 1) {
    throw 'Expected a fresh default victory for explicit campaign and shortcut coverage.'
}
$rescue = Get-SelectedPlanNames -Work G4
$weapons = Get-SelectedPlanNames -Work G2
if ('Rescue' -notin $rescue -or 'Weapons' -in $rescue -or 'Weapons' -notin $weapons -or 'Rescue' -in $weapons -or
    'Weapons' -notin (Get-SelectedPlanNames -Work G4 -Related)) { throw 'Incorrect rescue or weapon scope' }

foreach ($group in 'Recovery','Transactions') {
    if ('Parked trade' -in (Get-SelectedPlanNames -Group $group) -or
        'Parked trade' -notin (Get-SelectedPlanNames -Group $group -Related)) {
        throw "Wrong parked trade scope for $group"
    }
}
foreach ($recovery in 'G1','N1') {
    foreach ($transaction in 'C4','E1') {
        if ('Parked trade' -notin (Get-SelectedPlanNames -Work $recovery,$transaction)) {
            throw "Missing parked trade for $recovery and $transaction"
        }
    }
}
if ('Parked trade' -notin (Get-SelectedPlanNames -Group Recovery,Transactions) -or
    'Parked trade' -notin (Get-SelectedPlanNames -Group Transactions -Work N1) -or
    'Parked trade' -notin (Get-SelectedPlanNames -Group Recovery -Work E1) -or
    'Parked trade' -in (Get-SelectedPlanNames -Work G2,C4) -or
    'Parked trade' -in (Get-SelectedPlanNames -Work G1,A1)) {
    throw 'Incorrect combined parked trade coverage'
}

$repeat = Get-SelectedPlanNames -Work C5
if ('Repeat rewards' -notin $repeat -or 'Store recovery' -in $repeat -or
    'Store recovery' -in (Get-SelectedPlanNames -Work C5 -Related)) { throw 'Unexpected C5 recovery selection' }
$objectives = Get-SelectedPlanNames -Work C2
if ('Payout recovery' -notin $objectives) { throw 'C2 lost payout coverage' }
$hub = 'Hub assignments and delivery'
$doors = @(& "$PSScriptRoot/PlanChecks.ps1" -Work C3 -Related 6>$null)
if ($hub -notin $objectives -or $hub -in (Get-SelectedPlanNames -Work C3) -or $hub -notin $doors.Session) {
    throw 'Expected focused C2 and related C3 coverage for Hub assignments and delivery.'
}
$hubAction = ($doors | Where-Object Session -eq $hub).Action
foreach ($case in './scripts/Start-Hub.ps1 -Pair -Campaign','GREETING=1 ASSIGNMENT=1 TWO_BUTTONS=1',
                  'GREETING=1 ASSIGNMENT=story','GIVE=1','GIVE=reward','./tests/CheckThreat.ps1','./tests/CheckThreat.ps1 -Second') {
    if (!$hubAction.Contains($case)) { throw "Missing Hub case $case" }
}
# Focused assignments keep the short hidden pair. The related shop matrix
# covers that same check and consumes one Starter release, even across groups.
$focusedHub = @(& "$PSScriptRoot/PlanChecks.ps1" -Work C2 6>$null)
if ('Hub shop restoration' -in $focusedHub.Session -or
    @($focusedHub | Where-Object { $_.Action.Contains('./tests/CheckHiddenNpc.ps1') }).Count -ne 1) {
    throw 'Expected focused hidden NPC coverage.'
}
foreach ($plan in @(@{},@{Work='C2';Related=$true},@{Work='C3';Related=$true},
                    @{Work='C4';Related=$true},@{Work='E1';Related=$true},@{Group='Transactions','Campaign';Related=$true})) {
    $rows = @(& "$PSScriptRoot/PlanChecks.ps1" @plan 6>$null)
    $shop = @($rows | Where-Object Session -eq 'Hub shop restoration')
    $commands = $rows.Action -join ' '
    $writer = './tests/CheckStarterMeat.ps1 -RescuedRole Release -InspectHubShops'
    $starterArchive = '[ShopArchive] starter=<starter>'
    $checkout = './tests/CheckShopRestore.ps1 -HostCheckpoint <starter> -Checkout'
    $sale = '[ShopArchive] sale=<sale>'
    $replay = './tests/CheckShopRestore.ps1 -ReplayCheckout <sale>'
    if ($shop.Count -ne 1 -or $commands.Contains('CheckHiddenNpc.ps1') -or
        [regex]::Matches($commands,'CheckStarterMeat\.ps1 -RescuedRole Release').Count -ne 1 -or
        !$commands.Contains($writer) -or [regex]::Matches($commands,[regex]::Escape($starterArchive)).Count -ne 1 -or
        $commands.IndexOf($writer) -gt $commands.IndexOf($starterArchive) -or
        $commands.IndexOf($starterArchive) -gt $commands.IndexOf('-HostCheckpoint <starter>') -or
        [regex]::Matches($commands,'CheckShopRestore\.ps1').Count -ne 5 -or
        !$shop[0].Action.Contains('./tests/CheckShopRestore.ps1 for both local directions') -or
        !$shop[0].Action.Contains('./tests/CheckShopRestore.ps1 -HostCheckpoint <starter> -Repeat') -or
        [regex]::Matches($commands,'BuildMenuExercise\.ps1').Count -ne 1 -or
        !$shop[0].Action.Contains('./tests/CheckMenuShop.ps1 -HostCheckpoint <starter> -HeldScanner,') -or
        $commands.IndexOf('BuildMenuExercise.ps1') -gt $commands.IndexOf('CheckMenuShop.ps1') -or
        [regex]::Matches($shop[0].Action,'CheckMenuShop\.ps1').Count -ne 5 -or
        !$shop[0].Action.Contains('./tests/CheckMenuShop.ps1 -HostCheckpoint <starter> -SwapRoles -NativeStarter') -or
        !$shop[0].Action.Contains('./tests/CheckMenuShop.ps1 -HostCheckpoint <starter> -Travel -GrindDisconnect -HeldItem -Paid,') -or
        [regex]::Matches($shop[0].Action,' -Travel\b').Count -ne 1 -or
        !$shop[0].Action.Contains('./tests/CheckMenuShop.ps1 -HostCheckpoint <starter> -ActiveQuit') -or
        !$shop[0].Action.Contains('./tests/CheckMenuShop.ps1 -HostCheckpoint <starter> -HeldScanner -SwapRoles') -or
        !$shop[0].Action.Contains($checkout) -or !$shop[0].Action.Contains($replay) -or
        $shop[0].Action.IndexOf($checkout) -gt $shop[0].Action.IndexOf($sale) -or
        $shop[0].Action.IndexOf($sale) -gt $shop[0].Action.IndexOf($replay) -or
        !$shop[0].Action.Contains('./tests/CheckShopRestore.ps1 -EmptyHostSlot')) {
        throw 'Expected one Starter release and eleven Hub shop pairs with one checkout before its cold replay.'
    }
}
$merchants = @($doors | Where-Object Session -eq 'Merchant rooms')
if ($merchants.Count -ne 1 -or !$merchants[0].Action.Contains('./tests/CheckStarterMeat.ps1')) {
    throw 'Expected the shuffled merchant room matrix.'
}
foreach ($case in './tests/CheckStarterMeat.ps1 -RescuedRole Release','./tests/CheckOfficeRooms.ps1 -Release Fashion','./tests/CheckOfficeRooms.ps1 -Release Pocket','./tests/CheckHoardingMeat.ps1 -RescuedRole Release') {
    if ([regex]::Matches($merchants[0].Action,[regex]::Escape($case)).Count -ne 1) { throw "Missing merchant check $case" }
}
foreach ($name in 'Pocket','Fashion','Hoarding') {
    $id = $name.ToLowerInvariant()
    $action = $merchants[0].Action
    $marker = "[ShopArchive] $id=<$id>"
    $command = "./tests/CheckMenuShop.ps1 -HostCheckpoint <$id> -SwapRoles -Merchant $name"
    $writer = if ($name -eq 'Hoarding') { './tests/CheckHoardingMeat.ps1 -RescuedRole Release' } else { "./tests/CheckOfficeRooms.ps1 -Release $name" }
    if ([regex]::Matches($action,[regex]::Escape($marker)).Count -ne 1 -or
        $action.IndexOf($marker) -le $action.IndexOf($writer) -or
        $action.IndexOf($marker) -le $action.IndexOf('BuildMenuExercise.ps1') -or
        $action.IndexOf($command) -le $action.IndexOf($marker) -or
        [regex]::Matches($action,[regex]::Escape($command)).Count -ne 1) {
        throw "Missing or duplicated $name checkpoint consumption."
    }
}
# Mixed includes the reverse layout. Cold replay needs a fresh unrescued
# guest and a closed entrance, so keep it separate from the mixed pair.
function Assert-RescuePlan([object[]]$Rows) {
    $room = @($Rows | Where-Object Session -eq 'Warehouses rescue room')
    $mixed = './tests/CheckRescueRoom.ps1 -Mixed'
    $late = './tests/GuestRestart.ps1 -RescueRelease -VerifyDrops -RescueDeparture'
    $commands = $Rows.Action -join ' '
    if ($room.Count -ne 1 -or $room[0].Action -cne "$mixed then $late" -or
        [regex]::Matches($commands,'CheckRescueRoom\.ps1').Count -ne 1 -or
        [regex]::Matches($commands,'-RescueRelease\b').Count -ne 1 -or
        [regex]::Matches($commands,'-RescueDeparture\b').Count -ne 1) {
        throw 'Expected the mixed rescue comparison and one late departure replay.'
    }
}
Assert-RescuePlan $doors
foreach ($selection in @(@{},@{Work='C1','C2','C3','N1';Related=$true},@{Group='Recovery';Related=$true})) {
    Assert-RescuePlan @(& "$PSScriptRoot/PlanChecks.ps1" @selection 6>$null)
}
if ('Warehouses rescue room' -in (Get-SelectedPlanNames -Work C1,C2,C3,N1)) {
    throw 'The rescue comparison is a related check.'
}
$travel = ($doors | Where-Object Session -eq 'Shuffled recovery').Action
foreach ($case in '-FacilityShuffle -Uploads -InterruptedPeer Guest','-DelayedArrival -InterruptedPeer Host -MissingGuest') {
    if (!$travel -or !$travel.Contains("./tests/TravelRestart.ps1 $case")) { throw "Missing travel case $case" }
}
# The interrupted writer belongs to the three ordinary branches. The blocked
# reader must reuse that writer and remain in the same related session.
foreach ($selection in @(@{},@{Work='E1';Related=$true},@{Work='C4';Related=$true},
                         @{Group='Transactions';Work='C4','E1';Related=$true})) {
    $rows = @(& "$PSScriptRoot/PlanChecks.ps1" @selection 6>$null)
    $recovery = @($rows | Where-Object Session -eq 'Store recovery')
    $commands = $rows.Action -join ' '
    $writer = './tests/CheckBundleRecovery.ps1'
    $marker = 'Disposable store fixture <original>'
    $blocked = './tests/CheckBlockedHandoff.ps1 -ResumeFixture <original>'
    if ($recovery.Count -ne 1 -or [regex]::Matches($commands,'CheckBundleRecovery\.ps1').Count -ne 1 -or
        [regex]::Matches($commands,'CheckBlockedHandoff\.ps1').Count -ne 1) {
        throw 'Expected one bundle recovery and one blocked reader.'
    }
    $store = $recovery[0].Action
    if (!$store.Contains($writer) -or $store.IndexOf($marker) -le $store.IndexOf($writer) -or
        $store.IndexOf($blocked) -le $store.IndexOf($marker)) { throw 'Missing ATM writer ID before blocked reader.' }
    foreach ($case in '-Scoop','-Partial -ResumeFixture <original>','-Handoff -ResumeFixture <original>') {
        if ($store.Contains("./tests/StoreRestart.ps1 $case") -or
            !$recovery[0].Evidence.Contains("./tests/StoreRestart.ps1 $case")) { throw "Expected diagnostic only for $case" }
    }
}
if ((& "$PSScriptRoot/PlanChecks.ps1" -Group Transactions 6>$null).Action -match 'CheckBlockedHandoff\.ps1') {
    throw 'The blocked handoff is a related check.'
}
if ('Parked trade' -in $objectives -or 'Parked trade' -in (Get-SelectedPlanNames -Work C2,G1) -or
    'Parked trade' -in (Get-SelectedPlanNames -Work C2,C4)) {
    throw 'C2 alone cannot substitute for recovery or transaction work.'
}
$trade = @(& "$PSScriptRoot/PlanChecks.ps1" -Work C2 -Related 6>$null | Where-Object Session -eq 'Parked trade')
if ($trade.Count -ne 1) { throw 'Expected one related parked trade session for C2.' }
# Compare complete switch sets so combined or missing modes cannot pass by matching a substring.
$modes = foreach ($command in [regex]::Matches($trade[0].Action,'\./tests/CheckTradeRecovery\.ps1((?:\s+-[A-Za-z]+)*)')) {
    ($command.Groups[1].Value.Trim() -split '\s+' | Sort-Object) -join ' '
}
$expectedModes = '-CheckObjectives','-ArmsOrder -InterruptExtract','-ArmsOrder -BeforeCredit -InterruptExtract','-PendingExtraction','-BlockedTube'
if (@($modes).Count -ne $expectedModes.Count -or (Compare-Object $expectedModes $modes)) {
    throw 'Expected separate objective, interrupted Arms Procurement and pending extraction commands.'
}

$first = Get-SelectedPlanNames -Group Recovery,Transactions -Work C4,G1,C2
if (Compare-Object $first (Get-SelectedPlanNames -Work G1,N1,C4,E1,C2)) { throw 'Wrong union of overlapping selections' }
$related = Get-SelectedPlanNames -Group Recovery,Transactions -Work C4,G1,C2 -Related
if ('Store recovery' -in $first -or 'Store recovery' -notin $related -or
    @($first | Where-Object {
        $_ -notin $related -and !($_ -eq 'Vending stock' -and 'Shuffled campaign' -in $related)
    }).Count) { throw 'Related must extend first checks' }

foreach ($option in 'Work','Group') {
    $selection = @{ $option = 'MissingSelection' }
    try { $null = Get-SelectedPlanNames @selection }
    catch {
        if ($_.Exception.Message -notlike 'Unknown * MissingSelection.*') { throw }
        continue
    }
    throw "Accepted unknown $option"
}
Write-Host 'PASS plan selection and shared coverage'
