$ErrorActionPreference = 'Stop'
$build = Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$archive = Join-Path $build 'Concentus.1.1.6.zip'
$expected = '390EA75E6C1CCC37A5A5994B5500A5CF1AA9DE386BB5FE2FC698AACE08DF37A4'
if (!(Test-Path -LiteralPath $archive)) {
    $download = "$archive.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/concentus/1.1.6/concentus.1.1.6.nupkg' -OutFile $download
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $expected) {
            throw 'Unexpected Concentus download hash. No package installed.'
        }
        try { [IO.File]::Move($download,$archive) }
        catch [IO.IOException] {
            # A simultaneous build may have already published its download.
            if (![IO.File]::Exists($archive)) { throw }
        }
    } finally { [IO.File]::Delete($download) }
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
    throw "Unexpected Concentus package hash. Check $archive before retrying."
}
# Avoid replacing a verified assembly while another build is reading it.
$dll = Join-Path $build 'Concentus.dll'
$dllHash = '244A492639438609B88AC942A7694BA587BDF7693034E09F22436509C801E496'
if ((Test-Path -LiteralPath $dll) -and (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -eq $dllHash) {
    return
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$pending = "$dll.$([guid]::NewGuid().ToString('N')).tmp"
try {
    $package = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entry = $package.GetEntry('lib/net35/Concentus.dll')
        if (!$entry) { throw 'Concentus net35 assembly missing.' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$pending,$false)
    } finally { $package.Dispose() }
    if ((Get-FileHash -LiteralPath $pending -Algorithm SHA256).Hash -ne $dllHash) {
        throw 'Unexpected Concentus assembly hash. No assembly installed.'
    }
    if ([IO.File]::Exists($dll)) {
        [IO.File]::Replace($pending,$dll,[System.Management.Automation.Language.NullString]::Value)
    } else {
        try { [IO.File]::Move($pending,$dll) }
        catch [IO.IOException] {
            if (![IO.File]::Exists($dll) -or (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne $dllHash) { throw }
        }
    }
} finally { [IO.File]::Delete($pending) }
