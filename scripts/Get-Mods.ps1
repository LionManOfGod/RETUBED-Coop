# LionManOfGod's other mods travel inside the plugin, as the exact files of their own releases.
# The same file gives the same build ID, so a player with the separate mod can still join.
$ErrorActionPreference = 'Stop'
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) 'build\mods'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$mods = @(
    @('ConventionalDispenserAmmo', 'Conventional_Dispenser_Ammo', '1.2.0', 'DispenserAmmo.dll', '2FF0F925BEC30357712782BEDAAC1B0397F767B131AABDB15086E6A7924F43BA'),
    @('FacilityShuffle', 'Facility_Shuffle', '1.17.0', 'FacilityShuffle.dll', 'B90254141530AD8CB89F54921DC3DC31C8404EC1C394159157BBE74E3ED8B78F'),
    @('HitFeedback', 'Hit_Feedback_Regen', '1.3.0', 'HitFeedback.dll', '805477566C738D0E5F0E59A601FC077612DF15BCA6ACA9BBD62522FC918F2AA9'),
    @('QuietFacility', 'Quiet_Facility', '1.3.0', 'QuietFacility.dll', '6592799AD09E2007601FF2D84FC0C5786441B4D46895481B42C3BA50FD0A9ED8'),
    @('SprintBob', 'Sprint_Bob', '1.10.1', 'SprintBob.dll', 'BA6B6DACFA024E0419FA057D4E49CDD26A6BEAAC9E5089676B6128C40206119F')
)
foreach ($mod in $mods) {
    $repo, $name, $version, $file, $hash = $mod
    $dll = Join-Path $folder $file
    if ((Test-Path -LiteralPath $dll) -and (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -eq $hash) { continue }
    $zip = "$dll.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        Invoke-WebRequest "https://github.com/LionManOfGod/RETUBED-$repo/releases/download/v$version/LionManOfGod-$name-$version.zip" -OutFile $zip
        $package = [IO.Compression.ZipFile]::OpenRead($zip)
        try { [IO.Compression.ZipFileExtensions]::ExtractToFile($package.GetEntry($file), $dll, $true) } finally { $package.Dispose() }
    } finally { [IO.File]::Delete($zip) }
    if ((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash -ne $hash) { [IO.File]::Delete($dll); throw "Unexpected file for $name $version." }
}
