$ErrorActionPreference = 'Stop'

# PowerShell can parse "$reader == 1" as an assignment invoking a command
# named "=". Inspect only assignment operators, never strings or comments.
function Find-LauncherComparison($tree) {
    foreach ($assignment in $tree.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and $node.Operator -eq 'Equals'
    }, $true)) {
        $position = $assignment.ErrorPosition
        $text = $position.StartScriptPosition.GetFullScript()
        if ($text[$position.EndOffset] -eq '=' -or
            ($position.StartOffset -gt 0 -and $text[$position.StartOffset - 1] -eq '!')) {
            $position
        }
    }
}

foreach ($condition in 'if ($reader == 1) {}', 'if ($reader==1) {}', 'if ($reader != 1) {}') {
    $errors = $null
    $tree = [System.Management.Automation.Language.Parser]::ParseInput($condition, [ref]$null, [ref]$errors)
    if (!$errors.Count -and !(Find-LauncherComparison $tree)) { throw "Missed $condition" }
}

$root = Split-Path -Parent $PSScriptRoot
$scripts = Get-ChildItem -Path "$root/scripts",$PSScriptRoot -File -Recurse -Filter '*.ps1'
foreach ($script in $scripts) {
    $errors = $null
    $tree = [System.Management.Automation.Language.Parser]::ParseFile($script.FullName, [ref]$null, [ref]$errors)
    foreach ($hit in Find-LauncherComparison $tree) {
        throw "$($script.FullName):$($hit.StartLineNumber) use -eq or -ne for PowerShell comparisons."
    }
    if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
}
Write-Host "PASS PowerShell syntax and comparison operators in $($scripts.Count) scripts."
