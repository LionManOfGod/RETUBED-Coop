# Exercise both players' real backup and restore paths before a restart trial.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SourceProfile,
    [Parameter(Mandatory)][guid]$NewProfile,
    [string]$Lab = (Join-Path $PSScriptRoot '../build/lab')
)
$ErrorActionPreference = 'Stop'
if ($NewProfile -eq $SourceProfile -or $NewProfile -eq [guid]::Empty) { throw 'Use a new fixture ID.' }
$project = Split-Path -Parent $PSScriptRoot
function Get-ProfileManifest([string]$Root,[switch]$Original) {
    $rootPath = (Get-Item -LiteralPath $Root).FullName
    foreach ($file in Get-ChildItem -LiteralPath $rootPath -Recurse -File -Force) {
        $relative = $file.FullName.Substring($rootPath.Length + 1)
        if ($Original -and $relative -match '(^|[/\\])guest\.ticket') { continue }
        $stream = $file.OpenRead()
        try { "$relative $((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash)" }
        finally { $stream.Dispose() }
    }
}
foreach ($role in 'Host','Guest') {
    $profiles = Join-Path $Lab "Pair$role/profiles"
    if (Test-Path -LiteralPath "$profiles/$NewProfile") { throw "Existing $role fixture." }
    if (!(Test-Path -LiteralPath "$profiles/$SourceProfile/coop/player.id" -PathType Leaf)) {
        throw "Missing $role source identity."
    }
}
foreach ($role in 'Host','Guest') {
    $profiles = Join-Path $Lab "Pair$role/profiles"
    $source = "$profiles/$SourceProfile"
    $dest = "$profiles/$NewProfile"
    $archive = Join-Path ([IO.Path]::GetTempPath()) ("coop-$role-" + [guid]::NewGuid() + '.zip')
    & "$project/scripts/Export-Coop.ps1" -Mode Backup -Lab $source -Destination $archive
    try {
        $hash = (Get-FileHash -LiteralPath $archive).Hash
        & "$project/scripts/Restore-Coop.ps1" -Backup $archive -Lab $dest -ExpectedSha256 $hash
        $original = @(Get-ProfileManifest "$source/coop" -Original)
        $restored = @(Get-ProfileManifest "$dest/coop")
        if (!$original.Count -or (Compare-Object $original $restored -CaseSensitive)) {
            throw "$role campaign changed during backup and restore."
        }
        Write-Host "PASS $role backup restored $($original.Count) matching files without room tickets."
    } finally { [IO.File]::Delete($archive) }
}
