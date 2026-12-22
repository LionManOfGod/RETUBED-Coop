param([string]$Project = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'

# The desktop lab copies this DLL, while the loopback suite compiles its
# own sources. A passing suite alone cannot establish what the lab will run.
$plugin = Join-Path $Project 'build/RetubedCoop.dll'
$rebuild = "Run scripts/Build.ps1 in '$Project' before launching the lab."
if (!(Test-Path -LiteralPath $plugin -PathType Leaf)) {
    throw "Missing lab plugin '$plugin'. $rebuild"
}
$binary = Get-Item -LiteralPath $plugin
if (!$binary.Length) { throw "Empty lab plugin '$plugin'. $rebuild" }

$src = Join-Path $Project 'src'
if (!(Test-Path -LiteralPath $src -PathType Container)) {
    throw "Cannot check lab plugin freshness. Missing '$src'. Set -Project to the co-op checkout."
}
$inputs = @(Get-ChildItem -LiteralPath $src -Recurse -File -Filter '*.cs')
if (!$inputs.Count) {
    throw "Cannot check lab plugin freshness. No C# sources under '$src'. Set -Project to the co-op checkout."
}
$compilerScript = Join-Path $Project 'scripts/Build.ps1'
if (Test-Path -LiteralPath $compilerScript -PathType Leaf) {
    $inputs += Get-Item -LiteralPath $compilerScript
}
$newest = $inputs | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if ($newest.LastWriteTimeUtc -gt $binary.LastWriteTimeUtc) {
    throw "Stale lab plugin '$plugin'. '$($newest.FullName)' is newer. $rebuild"
}
