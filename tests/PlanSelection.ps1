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
if ('Payout recovery' -notin (Get-SelectedPlanNames -Work C2)) { throw 'C2 lost payout coverage' }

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
