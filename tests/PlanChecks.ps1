# Validate the plan against the live checklist. This script never starts a game.
[CmdletBinding()]
param([string[]]$Work,[switch]$Related,[string[]]$Group,[guid]$CompletedProfile,
      [ValidateSet('P0','P1','P2')][string[]]$Tier)
$ErrorActionPreference = 'Stop'
if ($PSBoundParameters.ContainsKey('CompletedProfile') -and $CompletedProfile -eq [guid]::Empty) {
    throw 'Supply a nonempty completed profile GUID.'
}
$docs = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs'
$checklist = Get-Content -LiteralPath "$docs/Remaining-work.md"
$expected = @{
    P0 = 'C1','C2','C3','C4','C5','G1','G2','G3','G4','N1'
    P1 = 'N2','N3','N4','V1','S1','E1','A1'
}
$gates = [ordered]@{
    VR='Two-PC VR'
    Campaign='Full campaign and sandbox'
    Load='Four-player load'
    Distribution='Distribution'
}
$headingTier = ''
$priorities = @{}
$release = @()
foreach ($line in $checklist) {
    if ($line.StartsWith('## ')) {
        $headingTier = if ($line -cmatch '^## (P[012])\b') { $Matches[1] } else { '' }
    } elseif ($line -cmatch '^\| ([A-Z]\d+) \|') {
        $id = $Matches[1]
        if ($priorities.ContainsKey($id)) { throw "Repeated checklist ID $id" }
        if ($id -cnotin $expected[$headingTier]) { throw "Unexpected priority for checklist ID $id under '$headingTier'" }
        $priorities[$id] = $headingTier
    } elseif ($headingTier -eq 'P2' -and $line -cmatch '^- \[[ xX]\] ') {
        if ($line -cnotmatch '^- \[[ xX]\] \*\*([^*]+)\.\*\*' -or $Matches[1] -cnotin $gates.Values) {
            throw "Unknown P2 release check $line"
        }
        $release += $Matches[1]
    }
}
foreach ($id in ($expected.P0 + $expected.P1)) {
    if (!$priorities.ContainsKey($id)) { throw "Missing checklist ID $id" }
}
foreach ($label in $gates.Values) {
    if (@($release -ceq $label).Count -ne 1) { throw "Expected one P2 release check for $label" }
}
$streams = @($priorities.Keys)
$all = $streams + @($gates.Keys)
foreach ($id in $Work) { if ($id -notin $all) { throw "Unknown work ID $id. Select from $all" } }
$groups = @{}
$groupIds = @{}
$sessions = [ordered]@{}
$covered = @{}
$primary = @{}
$section = ''
foreach ($line in Get-Content -LiteralPath "$docs/Test-plan.md") {
    if ($line.StartsWith('## ')) { $section = $line.Substring(3); continue }
    if (!$line.StartsWith('| ') -or $line -match '^\| (Group |Session |---)') { continue }
    $fields = @($line.Trim('|').Split('|') | ForEach-Object { $_.Trim() })
    if ($fields.Count -ne $(if ($section -eq 'Implementation groups') { 4 } else { 5 }) -or $fields -contains '') { throw "Malformed plan row $line" }
    $name,$codes,$action,$proof = $fields
    $ids = $codes -split ' +'
    if ($section -eq 'Implementation groups') {
        if ($groupIds.ContainsKey($name)) { throw "Repeated implementation group $name" }
        $groupIds[$name] = $ids
        foreach ($id in $ids) {
            if ($id -notin $streams -or $groups.ContainsKey($id)) { throw "Unknown or repeated assignment $id" }
            $groups[$id] = $name
        }
        continue
    }
    if ($section -ne 'Shared test sessions' -or $sessions.Contains($name)) { throw "Invalid or repeated session $name" }
    $name,$first,$codes,$action,$proof = $fields
    $ids = $codes -split ' +'
    foreach ($id in $first.Split(' ')) {
        if ($id -eq '-') { continue }
        if ($id -notin $ids) { throw "Missing primary coverage for $id in $name" }
        $primary[$id] = $true
    }
    foreach ($id in $ids) {
        if ($id -eq 'All') { continue }
        if ($id -notin $all) { throw "Unknown coverage ID $id" }
        $covered[$id] = $true
    }
    foreach ($path in [regex]::Matches(($action+' '+$proof),'\./(?:scripts|tests)/[A-Za-z0-9-]+\.ps1')) {
        if (!(Test-Path -LiteralPath (Join-Path (Split-Path -Parent $PSScriptRoot) $path.Value))) {
            throw "Missing test command $($path.Value)"
        }
    }
    $sessions[$name] = [pscustomobject]@{ Session=$name; First=$first; Covers=$codes; Action=$action.Replace([string][char]96,''); Evidence=$proof }
}
if (!$streams.Count -or $groups.Count -ne $streams.Count) { throw 'Incomplete workstream assignment.' }
foreach ($id in $all) { if (!$covered[$id] -or !$primary[$id]) { throw "Missing targeted session for $id" } }
# Union tiers, groups and explicit selections. The Campaign group contains C1/C2/C3/C5,
# while -Work Campaign selects the separate release requirement.
$selected = @($Work | Where-Object { $_ })
foreach ($priority in $Tier) {
    if ($priority -eq 'P2') { $selected += @($gates.Keys) }
    else { $selected += @($streams | Where-Object { $priorities[$_] -eq $priority }) }
}
foreach ($name in $Group) {
    if (!$groupIds.ContainsKey($name)) { throw "Unknown implementation group $name. Select from $($groupIds.Keys | Sort-Object)" }
    $selected += $groupIds[$name]
}
# The trade across a restart is a first check only for changes spanning both areas.
$parkedTrade = ('G1' -in $selected -or 'N1' -in $selected) -and ('C4' -in $selected -or 'E1' -in $selected)
$core = @($priorities.Values -eq 'P0').Count
$multiplayer = @($priorities.Values -eq 'P1').Count
Write-Host "Checklist totals  P0 core $core  |  P1 multiplayer $multiplayer  |  P2 release checks $($release.Count)"
$chosen = @{}
foreach ($session in $sessions.Values) {
    $ids = if ($Related) { $session.Covers.Split(' ') } else { $session.First.Split(' ') }
    if (!$selected -or 'All' -in $ids -or (!$Related -and $parkedTrade -and $session.Session -eq 'Parked trade') -or
        @($ids | Where-Object { $_ -in $selected }).Count) { $chosen[$session.Session] = $true }
}
# The shuffled victory can validate the same first-stage VendO on the
# same pair. Keep the short standalone check for focused stock work.
if ($chosen['Shuffled campaign'] -and $chosen['Vending stock']) {
    $run = $sessions['Shuffled campaign']
    $stock = $sessions['Vending stock']
    $run.Action = './tests/FullCampaign.ps1 -FacilityShuffle -VendoReplacement -AutoGrid with RETUBED_COOP_TRIAL_GRID_LATE_DRAW=1 and RETUBED_COOP_TRIAL_DRONE=1 in that shell.'
    $run.Evidence += ' ' + $stock.Evidence
    $run.First += ' ' + $stock.First
    $run.Covers = (($run.Covers + ' ' + $stock.Covers).Split(' ') | Select-Object -Unique) -join ' '
    [void]$chosen.Remove('Vending stock')
}
# The smoke shop trials repeat hidden NPC and original-actor checks.
if ($chosen['Hub shop restoration']) {
    $hub = $sessions['Hub assignments and delivery']
    $hub.Action = $hub.Action.Replace('./tests/CheckHiddenNpc.ps1','the hidden NPC check in Hub shop restoration')
    if ($chosen['Merchant rooms']) {
        $shops = $sessions['Hub shop restoration']
        $shops.Action = $shops.Action.Replace(' Build the separate test plugin with ./tests/BuildMenuExercise.ps1 once.','')
        $shops.Action = $shops.Action.Replace(' If needed, run ./tests/CheckStarterMeat.ps1 -RescuedRole Release -InspectHubShops once.','')
    }
}
# Only the default victory produces the common fixture. Keep an explicit
# continuity check even if the caller has a prior profile available.
$source = 'Campaign continuity'
$parameter = '-CompletedProfile <guid>'
foreach ($session in $sessions.Values) {
    if (!$chosen[$session.Session] -or !$session.Action.Contains($parameter) -or $chosen[$source]) { continue }
    if ($CompletedProfile) {
        $session.Action = $session.Action.Replace($parameter,"-CompletedProfile $CompletedProfile")
    } else {
        $chosen[$source] = $true
    }
}
foreach ($session in $sessions.Values) {
    if ($chosen[$session.Session]) { $session }
}
