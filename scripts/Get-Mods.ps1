# LionManOfGod's other mods travel inside the plugin, as the exact files of their own releases.
# The same file gives the same build ID, so a player with the separate mod can still join.
$ErrorActionPreference = 'Stop'
$folder = Join-Path (Split-Path -Parent $PSScriptRoot) 'build\mods'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$mods = @(
    @('ConventionalDispenserAmmo', 'Conventional_Dispenser_Ammo', '1.1.2', 'DispenserAmmo.dll', '383F38B6EFB21EB3319D777792FE34503C6923D776775D7BCB2AE5477FC71C3B'),
    @('FacilityShuffle', 'Facility_Shuffle', '1.16.0', 'FacilityShuffle.dll', '10CF33FC87AAA31C6AF77D5D573B3841804A7CABE4ED8FE5ED90EF8D7EFBB773'),
    @('HitFeedback', 'Hit_Feedback_Regen', '1.2.0', 'HitFeedback.dll', 'DF3450C5DC11FF3445CBD032C30B2C9EBCE143AC40EE14E828BC95B7AD2F39D0'),
    @('QuietFacility', 'Quiet_Facility', '1.2.1', 'QuietFacility.dll', '09A732240086A2E93DA79B15AA480BFDE7543AB1047797F5A970D99DFCDC1FC7'),
    @('SprintBob', 'Sprint_Bob', '1.10.0', 'SprintBob.dll', 'A3DEAB0374B4820E9512053ADE0294AAF33E8746899770C3C48E2A476F64E197')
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
