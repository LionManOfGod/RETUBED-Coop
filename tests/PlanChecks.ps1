# Validate the plan against the live checklist. This script never starts a game.
[CmdletBinding()]
param([string[]]$Work,[switch]$Related,[string[]]$Group,[guid]$CompletedProfile,
      [ValidateSet('P0','P1','P2')][string[]]$Tier,[string[]]$Task,[switch]$OpenTasks)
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
# History uses a plain ## heading per result. Index only for checked-off tasks.
function Read-TaskHistory([string]$Path) {
    $sections = [Collections.Generic.Dictionary[string,Text.StringBuilder]]::new([StringComparer]::Ordinal)
    $section = $null
    foreach ($line in Get-Content -LiteralPath $Path) {
        if ($line -cmatch '^## (.+)$') {
            $anchor = ($Matches[1].Trim().ToLowerInvariant() -creplace '[^a-z0-9 _-]','').Replace(' ','-')
            if (!$anchor -or $sections.ContainsKey($anchor)) { throw "Ambiguous test history heading $line" }
            $section = [Text.StringBuilder]::new()
            $sections.Add($anchor,$section)
        } elseif ($null -ne $section) {
            [void]$section.AppendLine($line)
        }
    }
    return ,$sections
}

# Exact tasks select their assigned session, not every related branch of the workstream.
$taskMode = $OpenTasks -or $PSBoundParameters.ContainsKey('Task')
$tasksBySession = @{}
if ($taskMode) {
    if ($Related -or ($PSBoundParameters.ContainsKey('Task') -and ($OpenTasks -or $selected.Count -or !$Task))) {
        throw 'Use -Task alone or filter -OpenTasks by group, work or tier. Omit -Related.'
    }
    $index = @{}
    $history = $null
    $assigned = @{}
    foreach ($line in Get-Content -LiteralPath "$docs/Work-checklist.md") {
        if (!$line.StartsWith('| ') -or $line -match '^\| (Done |---)') { continue }
        $cols = @($line.Trim('|').Split('|') | ForEach-Object { $_.Trim() })
        if ($cols.Count -ne 5 -or $cols[0] -notmatch '^\[[ xX]\]$' -or
            $cols[1] -cnotmatch '^([A-Z][0-9]|VR|Campaign|Load|Distribution)\.[0-9]{2}$' -or
            !$cols[2] -or !$cols[4] -or !$sessions.Contains($cols[3])) { throw "Invalid task row $line" }
        $id = $cols[1]
        $workId = $id.Split('.')[0]
        $name = $cols[3]
        if ($workId -notin $all -or $workId -eq 'S1' -or $name -eq 'Range checks' -or $index.ContainsKey($id)) {
            throw "Repeated, deferred or unknown task $id"
        }
        $closed = $cols[0] -ne '[ ]'
        if ($closed) {
            if ($null -eq $history) { $history = Read-TaskHistory "$docs/Test-history.md" }
            $links = [regex]::Matches($cols[4],'\[[^\[\]]+\]\(Test-history\.md#([^)]+)\)')
            if (!$links.Count) { throw "Missing test evidence for $id" }
            $named = $false
            foreach ($link in $links) {
                $anchor = $link.Groups[1].Value
                if (!$history.ContainsKey($anchor)) { throw "Unknown history section for $id at $anchor" }
                if ($history[$anchor].ToString() -cmatch ('(?<![\w.])' + [regex]::Escape($id) + '(?!\w|\.\w)')) {
                    $named = $true
                }
            }
            if (!$named) { throw "Linked history does not name $id" }
        }
        if ($workId -notin $sessions[$name].Covers.Split(' ')) { throw "Session $name does not cover $id" }
        $index[$id] = [pscustomobject]@{ Id=$id; Work=$workId; Session=$name; Closed=$closed; Action=$cols[2]; Evidence=$cols[4] }
        $assigned[$workId] = $true
    }
    foreach ($code in $all) {
        if ($code -ne 'S1' -and !$assigned[$code]) { throw "No task assigned for $code" }
    }
    foreach ($id in $Task) { if (!$index.ContainsKey($id)) { throw "Unknown task $id" } }
    $chosen.Clear()
    foreach ($item in $index.Values) {
        if ($OpenTasks) {
            if ($item.Closed -or ($selected.Count -and $item.Work -notin $selected)) { continue }
        } elseif ($item.Id -notin $Task) { continue }
        $chosen[$item.Session] = $true
        $tasksBySession[$item.Session] = @($tasksBySession[$item.Session]) + $item.Id
    }
    if (!$chosen.Count) { return }
    $chosen['Local checks'] = $true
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
    if ($taskMode) {
        $tasksBySession[$run.Session] = @($tasksBySession[$run.Session]) + @($tasksBySession[$stock.Session])
    }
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
    if (!$chosen[$session.Session]) { continue }
    if ($taskMode) {
        $ids = [string[]]@($tasksBySession[$session.Session] | Where-Object { $_ } | Sort-Object -Unique)
        $session | Add-Member -NotePropertyName TaskIds -NotePropertyValue $ids
        $tasks = @($ids | ForEach-Object { $index[$_] })
        $session | Add-Member -NotePropertyName Tasks -NotePropertyValue $tasks
        # Keep full release requirements in the source matrix while range work is deferred.
        $session.Covers = ($session.Covers.Split(' ') | Where-Object { $_ -ne 'S1' }) -join ' '
        $session.Action = $session.Action.Replace(', guest exit and both ranges', ' and guest exit').Replace('campaign and range cases','campaign cases').Replace('interaction and moving-target segment','campaign interaction segment')
    }
    $session
}
