# Builds the release zip: the plugin, its codec, Epic's library, the licenses and the manifest.
param([string]$Root = $env:RETUBED_ROOT)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
& "$PSScriptRoot/Build.ps1" -Root $Root | Out-Null
$version = (Get-Content -Raw "$project/package/manifest.json" | ConvertFrom-Json).version_number
$source = Get-Content -Raw "$project/src/Plugin/PresencePlugin.cs"
if ($source -notmatch "BepInPlugin\(`"lionmanofgod\.coop`", `"Multiplayer by LionManOfGod`", `"$([regex]::Escape($version))`"\)") {
    throw "The plugin and manifest versions differ. Manifest: $version."
}
if ((Get-Item "$project/build/RetubedCoop.dll").Length -gt 60MB) { throw 'The launcher cannot read a plugin over 64 MB, and then refuses its updates.' }
if (!(Test-Path "$project/build/EOSSDK-Win64-Shipping.dll")) { throw 'A release needs internet play. Put the Epic SDK and keys next to the project.' }
$epicNotice = Get-ChildItem "$project-private/eos-*/ThirdPartyNotices/ThirdPartySoftwareNotice.txt" | Select-Object -Last 1
Copy-Item $epicNotice "$project/build/EPIC-THIRD-PARTY-NOTICES.txt" -Force
$zip = "$project/build/LionManOfGod-LionMan_Coop-$version.zip"
Compress-Archive -Force -DestinationPath $zip -Path "$project/build/RetubedCoop.dll","$project/build/Concentus.dll","$project/build/Voices",
    "$project/build/EOSSDK-Win64-Shipping.dll","$project/build/EPIC-THIRD-PARTY-NOTICES.txt",
    "$project/LICENSE","$project/package/THIRD-PARTY-NOTICES.txt","$project/package/manifest.json"
Get-Item $zip
"SHA-256 $((Get-FileHash $zip).Hash.ToLower())"
