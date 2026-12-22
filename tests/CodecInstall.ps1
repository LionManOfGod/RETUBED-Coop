# Use the previously verified NuGet cache as an offline response. Never
# replace the developer's codec or reach the network during failure tests.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$fixturePackage = Join-Path $project 'build/Concentus.1.1.6.zip'
if (!(Test-Path -LiteralPath $fixturePackage)) { throw 'Run scripts/Get-Codec.ps1 first.' }
$fixture = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('coop-codec-' + [guid]::NewGuid()))).FullName
try {
    $scripts = [IO.Directory]::CreateDirectory("$fixture/scripts")
    $get = "$($scripts.FullName)/Get-Codec.ps1"
    Copy-Item -LiteralPath "$project/scripts/Get-Codec.ps1" -Destination $get
    $cache = "$fixture/build/Concentus.1.1.6.zip"
    $assembly = "$fixture/build/Concentus.dll"
    function Invoke-WebRequest([string]$Uri,[string]$OutFile) {
        if ($Uri -ne 'https://api.nuget.org/v3-flatcontainer/concentus/1.1.6/concentus.1.1.6.nupkg') {
            throw 'Unexpected package URL.'
        }
        if ($mode -eq 'cached') { throw 'Cached install attempted a download.' }
        if ($mode -eq 'success') { [IO.File]::Copy($fixturePackage,$OutFile); return }
        [IO.File]::WriteAllBytes($OutFile,[byte[]](80,75,3,4))
        if ($mode -eq 'interrupt') { throw 'Simulated download interruption.' }
    }
    foreach ($mode in 'interrupt','truncated') {
        $reason = ''
        try { & $get } catch { $reason = $_.Exception.Message }
        $expectedError = if ($mode -eq 'interrupt') { 'Simulated download interruption.' } else { 'Unexpected Concentus download hash*' }
        if ($reason -notlike $expectedError -or (Get-ChildItem -LiteralPath "$fixture/build" -Force)) {
            throw "Failed download left an invalid cache or unexpected error ($mode) $reason"
        }
    }
    $mode = 'success'
    & $get
    $expectedHash = (Get-FileHash -LiteralPath $assembly).Hash
    if ($expectedHash -ne '244A492639438609B88AC942A7694BA587BDF7693034E09F22436509C801E496') {
        throw 'Installed an unexpected assembly.'
    }
    $mode = 'cached'
    [IO.File]::WriteAllText($assembly,'broken')
    & $get
    if ((Get-FileHash -LiteralPath $assembly).Hash -ne $expectedHash) { throw 'Damaged DLL not restored.' }
    & $get
    [IO.File]::WriteAllText($cache,'invalid')
    $reason = ''
    try { & $get } catch { $reason = $_.Exception.Message }
    if ($reason -notlike 'Unexpected Concentus package hash*' -or
        (Get-FileHash -LiteralPath $assembly).Hash -ne $expectedHash -or
        (Get-ChildItem -LiteralPath "$fixture/build" -Filter '*.tmp')) { throw 'Invalid archive mishandled.' }
    Write-Host 'PASS interrupted and truncated codec downloads, clean retry, cached repair and invalid package rejection.'
} finally {
    if ((Split-Path -Parent $fixture) -ne [IO.Path]::GetTempPath().TrimEnd('\','/') -or
        (Split-Path -Leaf $fixture) -notmatch '^coop-codec-[0-9a-f-]{36}$') { throw 'Unexpected codec test path.' }
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
