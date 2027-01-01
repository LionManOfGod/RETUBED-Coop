param([string]$Root = $env:RETUBED_ROOT)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$Root) { $Root = Split-Path -Parent (Split-Path -Parent $project) }
$lab = Join-Path $project "build/compat-check/$([guid]::NewGuid())"
& "$project/scripts/Build.ps1" -Root $Root | Out-Null
$expected = (Get-FileHash "$project/build/RetubedCoop.dll").Hash
# Use identical dependencies in both disposable builds. Refer to the original
# SDK location without copying private credentials into either checkout.
$priorEpic = $env:RETUBED_COOP_EPIC
try {
    if (!$priorEpic) { $env:RETUBED_COOP_EPIC = "$project-private" }
    foreach ($format in 'lf','crlf') {
        $work = Join-Path $lab "player, format=$format"
        New-Item -ItemType Directory -Path "$work/scripts","$work/build" -Force | Out-Null
        Copy-Item "$project/scripts/Build.ps1","$project/scripts/Get-Codec.ps1","$project/scripts/Get-Mods.ps1" "$work/scripts"
        Copy-Item -LiteralPath "$project/build/mods" -Destination "$work/build" -Recurse
        Copy-Item -LiteralPath "$project/assets" -Destination $work -Recurse
        Copy-Item "$project/build/Concentus.dll","$project/build/Concentus.1.1.6.zip" "$work/build"
        Copy-Item "$project/src" "$work" -Recurse
        Get-ChildItem "$work/src" -Filter *.cs -Recurse | ForEach-Object {
            $content = [IO.File]::ReadAllText($_.FullName).Replace("`r`n","`n")
            if ($format -eq 'crlf') { $content = $content.Replace("`n","`r`n") }
            [IO.File]::WriteAllText($_.FullName,$content)
        }
        & "$work/scripts/Build.ps1" -Root $Root | Out-Null
        if ((Get-FileHash "$work/build/RetubedCoop.dll").Hash -ne $expected) {
            throw "Different plugin for $format in $work"
        }
    }
    Set-Content "$work/src/Changed.cs" 'internal class Changed {}'
    & "$work/scripts/Build.ps1" -Root $Root | Out-Null
    if ((Get-FileHash "$work/build/RetubedCoop.dll").Hash -eq $expected) {
        throw 'Changed assembly matched the original'
    }
    "PASS Plugin is stable across checkout paths and line endings and detects changed code."
} finally {
    $env:RETUBED_COOP_EPIC = $priorEpic
}
