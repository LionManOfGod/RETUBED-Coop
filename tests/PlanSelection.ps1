# Exercise plan selection without running any of the listed commands.
$ErrorActionPreference = 'Stop'
function Get-SelectedPlanNames {
    param([string[]]$Work, [string[]]$Group, [switch]$Related)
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
                  'GREETING=1 ASSIGNMENT=story','GIVE=1','GIVE=reward','./tests/CheckThreat.ps1','./tests/CheckThreat.ps1 -Second','./tests/CheckHiddenNpc.ps1') {
    if (!$hubAction.Contains($case)) { throw "Missing Hub case $case" }
}
$travel = ($doors | Where-Object Session -eq 'Shuffled recovery').Action
foreach ($case in '-FacilityShuffle -Uploads -InterruptedPeer Guest','-DelayedArrival -InterruptedPeer Host') {
    if (!$travel -or !$travel.Contains("./tests/TravelRestart.ps1 $case")) { throw "Missing travel case $case" }
}
$store = (& "$PSScriptRoot/PlanChecks.ps1" -Work E1 -Related 6>$null | Where-Object Session -eq 'Store recovery').Action
if (!$store.Contains('./tests/CheckBundleRecovery.ps1')) { throw 'Missing combined bundle recovery.' }
foreach ($case in '-Scoop','-Partial -ResumeFixture <original>','-Handoff -ResumeFixture <original>') {
    if (!$store -or !$store.Contains("./tests/StoreRestart.ps1 $case")) { throw "Missing shared store case $case" }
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
$expectedModes = '-CheckObjectives','-ArmsOrder -InterruptExtract','-PendingExtraction'
if (@($modes).Count -ne $expectedModes.Count -or (Compare-Object $expectedModes $modes)) {
    throw 'Expected separate objective, interrupted Arms Procurement and pending extraction commands.'
}

$first = Get-SelectedPlanNames -Group Recovery,Transactions -Work C4,G1,C2
if (Compare-Object $first (Get-SelectedPlanNames -Work G1,N1,C4,E1,C2)) { throw 'Wrong union of overlapping selections' }
$related = Get-SelectedPlanNames -Group Recovery,Transactions -Work C4,G1,C2 -Related
if ('Store recovery' -in $first -or 'Store recovery' -notin $related -or
    @($first | Where-Object { $_ -notin $related }).Count) { throw 'Related must extend first checks' }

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
