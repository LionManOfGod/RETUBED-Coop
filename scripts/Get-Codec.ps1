$ErrorActionPreference = 'Stop'
$build = Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$archive = Join-Path $build 'Concentus.1.1.6.zip'
$expected = '390EA75E6C1CCC37A5A5994B5500A5CF1AA9DE386BB5FE2FC698AACE08DF37A4'
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/concentus/1.1.6/concentus.1.1.6.nupkg' -OutFile $archive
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
Expand-Archive -LiteralPath $archive -DestinationPath "$build/opus" -Force
Copy-Item "$build/opus/lib/net35/Concentus.dll" "$build/Concentus.dll" -Force
