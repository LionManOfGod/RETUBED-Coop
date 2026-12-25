# Builds the release zip: the plugin, its codec, both licenses and the manifest.
param([string]$Root = $env:RETUBED_ROOT)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
& "$PSScriptRoot/Build.ps1" -Root $Root | Out-Null
$version = (Get-Content -Raw "$project/package/manifest.json" | ConvertFrom-Json).version_number
$source = Get-Content -Raw "$project/src/Plugin/PresencePlugin.cs"
if ($source -notmatch "BepInPlugin\(`"lionmanofgod\.coop`", `"Multiplayer by LionManOfGod`", `"$([regex]::Escape($version))`"\)") {
    throw "The plugin and manifest versions differ. Manifest: $version."
}
$zip = "$project/build/LionManOfGod-LionMan_Coop-$version.zip"
Compress-Archive -Force -DestinationPath $zip -Path "$project/build/RetubedCoop.dll","$project/build/Concentus.dll",
    "$project/LICENSE","$project/package/THIRD-PARTY-NOTICES.txt","$project/package/manifest.json"
Get-Item $zip
"SHA-256 $((Get-FileHash $zip).Hash.ToLower())"
