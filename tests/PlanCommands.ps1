# Validate complete inline script examples, without running them. A placeholder
# such as <starter> supplies one argument. Prose and runtime guards are separate.
param([string]$Project = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$Project = (Resolve-Path -LiteralPath $Project).Path

function Test-ExampleParameters($Set,[string[]]$Words) {
    $seen = @{}
    for ($i = 1; $i -lt $Words.Count; $i++) {
        if ($Words[$i] -notmatch '^-([A-Za-z]\w*)$') { return $false }
        $name = $Matches[1]
        $option = $Set.Parameters | Where-Object Name -eq $name
        if (!$option -or $seen.ContainsKey($name)) { return $false }
        $seen[$name] = $true
        if ($option.ParameterType -eq [switch]) { continue }
        $i++
        if ($i -ge $Words.Count -or $Words[$i] -match '^-[A-Za-z]') { return $false }
        $value = $Words[$i]
        if ($value -match '^<[\w-]+>$') { continue }
        foreach ($rule in $option.Attributes) {
            if ($rule -is [Management.Automation.ValidateSetAttribute]) {
                if ($rule.IgnoreCase -and $value -notin $rule.ValidValues) { return $false }
                if (!$rule.IgnoreCase -and $value -cnotin $rule.ValidValues) { return $false }
            }
        }
    }
    foreach ($option in $Set.Parameters) {
        if ($option.IsMandatory -and !$seen.ContainsKey($option.Name)) { return $false }
    }
    return $true
}

$shared = $false
$checked = 0
foreach ($line in Get-Content -LiteralPath "$Project/docs/Test-plan.md") {
    if ($line.StartsWith('## ')) { $shared = $line -ceq '## Shared test sessions'; continue }
    if (!$shared -or !$line.StartsWith('| ')) { continue }
    foreach ($example in [regex]::Matches($line,'`(\./(?:tests|scripts)/[^`]+)`')) {
        $words = $example.Groups[1].Value.Trim() -split '\s+'
        if ($words[0] -notmatch '^\./(?:tests|scripts)/[\w-]+\.ps1$') {
            throw "Unexpected plan script path in $($example.Value)"
        }
        $file = Join-Path $Project $words[0]
        $command = Get-Command -Name $file -CommandType ExternalScript
        $valid = $false
        foreach ($set in $command.ParameterSets) {
            if (Test-ExampleParameters $set $words) { $valid = $true; break }
        }
        if (!$valid) { throw "No matching parameter set for $($example.Value)" }
        $checked++
    }
}
if (!$checked) { throw 'No shared plan commands found.' }
Write-Host "PASS declared parameter sets for $checked shared plan commands."
