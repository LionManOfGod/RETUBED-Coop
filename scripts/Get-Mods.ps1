# LionManOfGod's other mods travel inside the plugin, as the exact files of their own releases.
# The same file gives the same build ID, so a player with the separate mod can still join.
$ErrorActionPreference = 'Stop'
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) 'build\mods'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$mods = @(
    @('ConventionalDispenserAmmo', 'Conventional_Dispenser_Ammo', '1.2.0', 'DispenserAmmo.dll', '2FF0F925BEC30357712782BEDAAC1B0397F767B131AABDB15086E6A7924F43BA'),
    @('FacilityShuffle', 'Facility_Shuffle', '1.17.1', 'FacilityShuffle.dll', 'E6D44DF99987A9844A13CDD01140AB5BCC96A5DEACD87A10DC304272E6AE458F'),
    @('HitFeedback', 'Hit_Feedback_Regen', '1.3.1', 'HitFeedback.dll', '2B9A0BD2290255044443E057D0D53A4854DF7E5DDDB59BE723DCCBBE3A6AA2AD'),
    @('QuietFacility', 'Quiet_Facility', '1.3.0', 'QuietFacility.dll', '6592799AD09E2007601FF2D84FC0C5786441B4D46895481B42C3BA50FD0A9ED8'),
    @('SprintBob', 'Sprint_Bob', '1.10.2', 'SprintBob.dll', '4517DE75618999C57663C3F70EC0EB9D0C3BE436DC4D6FA84849338665035867')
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
