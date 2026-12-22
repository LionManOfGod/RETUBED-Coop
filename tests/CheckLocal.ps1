[CmdletBinding()]
param([switch]$Compatibility)
# Run from an idle desktop lab. This command does not launch a game.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
Push-Location $project
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    foreach ($script in Get-ChildItem -Path scripts,tests -File -Recurse -Filter '*.ps1') {
        $errors = $null
        $null = [System.Management.Automation.Language.Parser]::ParseFile($script.FullName,[ref]$null,[ref]$errors)
        if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
    }
    & ./tests/PlanSelection.ps1
    & ./tests/ColdReturnEvidence.ps1
    git diff --check
    if ($LASTEXITCODE) { throw 'Working tree whitespace check failed.' }
    git diff --cached --check
    if ($LASTEXITCODE) { throw 'Staged whitespace check failed.' }
    if ($Compatibility) {
        & ./tests/BuildCompatibility.ps1
    } else {
        & ./scripts/Build.ps1
    }
    & ./tests/CodecInstall.ps1
    & ./tests/ExportCoop.ps1
    & ./tests/RestoreCoop.ps1
    & ./tests/Tailnet.ps1
    dotnet run --project tests -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Protocol or loopback checks failed.' }
    $hash = (Get-FileHash -LiteralPath ./build/RetubedCoop.dll).Hash
    Write-Host "PASS local checks in $([int]$timer.Elapsed.TotalSeconds)s. Plugin SHA256 $hash"
} finally {
    Pop-Location
}
