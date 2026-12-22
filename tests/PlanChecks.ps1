# Validate the plan against the live checklist. This script never starts a game.
[CmdletBinding()]
param([string[]]$Work,[switch]$Related)
$ErrorActionPreference = 'Stop'
$docs = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs'
$checklist = Get-Content -LiteralPath "$docs/Remaining-work.md"
$streams = @(foreach ($line in $checklist) {
    if ($line -cmatch '^\| ([A-Z]\d+) \|') { $Matches[1] }
})
$gates = [ordered]@{
    VR='Two-PC VR'
    Campaign='Full campaign and sandbox'
    Load='Four-player load'
    Distribution='Distribution'
}
foreach ($label in $gates.Values) {
    if (!($checklist -match ('^- \[[ xX]\] \*\*'+[regex]::Escape($label)+'\.\*\*'))) {
        throw "Missing release check $label"
    }
}
$all = $streams + @($gates.Keys)
foreach ($id in $Work) { if ($id -notin $all) { throw "Unknown work ID $id. Select from $all" } }
$groups = @{}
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
foreach ($session in $sessions.Values) {
    $ids = if ($Related) { $session.Covers.Split(' ') } else { $session.First.Split(' ') }
    if (!$Work -or 'All' -in $ids -or @($ids | Where-Object { $_ -in $Work }).Count) { $session }
}
