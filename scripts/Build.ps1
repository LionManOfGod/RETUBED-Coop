param([string]$Root = $env:RETUBED_ROOT)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$Root) { $Root = Split-Path -Parent (Split-Path -Parent $project) }
$core = Join-Path $Root 'recompdata\mods\BepInEx\core'
$managed = Join-Path $Root 'recompdata\game\RETUBED_Data\Managed'
$dotnet = Join-Path $Root 'app\dotnet\dotnet.exe'
$compiler = Join-Path $Root 'app\tools\roslyn\tasks\net6.0\bincore\csc.dll'
$output = Join-Path $project 'build'
foreach ($required in @($compiler, $dotnet, "$managed\Footlong.dll", "$core\BepInEx.dll")) {
    if (!(Test-Path -LiteralPath $required)) { throw "Missing $required. Set RETUBED_ROOT to your installation." }
}
New-Item -ItemType Directory -Path $output -Force | Out-Null
$refs = Get-ChildItem "$managed\*.dll","$core\BepInEx.dll","$core\0Harmony.dll","$core\Mono.Cecil.dll" | ForEach-Object { '-r:"{0}"' -f $_.FullName }
[Array]::Sort($refs, [StringComparer]::Ordinal)
& "$PSScriptRoot/Get-Codec.ps1"
& "$PSScriptRoot/Get-Mods.ps1"
$refs += '-r:"{0}/Concentus.dll"' -f $output
$sources = (Get-ChildItem "$project\src" -Recurse -Filter '*.cs').FullName
[Array]::Sort($sources, [StringComparer]::Ordinal)
# Internet play needs Epic's SDK and the keys of the mod's Epic product. Neither may be in this repository.
# Without them the build works, with Tailscale and LAN only.
$epic = if ($env:RETUBED_COOP_EPIC) { $env:RETUBED_COOP_EPIC } else { "$project-private" }
$sdk = Get-ChildItem $epic -Directory -Filter 'eos-*' -ErrorAction SilentlyContinue | Where-Object { Test-Path "$($_.FullName)\SDK\Source" } | Select-Object -Last 1
$online = @()
Remove-Item "$output\EOSSDK-Win64-Shipping.dll" -ErrorAction SilentlyContinue
if ($sdk -and (Test-Path "$epic\epic-keys.txt")) {
    $sources += (Get-ChildItem "$($sdk.FullName)\SDK\Source" -Recurse -Filter '*.cs').FullName | Sort-Object
    $online = '-define:COOP_EPIC;EOS_PLATFORM_WINDOWS_64','-unsafe',('-resource:"{0}",epic/keys' -f "$epic\epic-keys.txt")
    Copy-Item "$($sdk.FullName)\SDK\Bin\EOSSDK-Win64-Shipping.dll" $output
} else { Write-Warning 'Building without internet play: no Epic SDK or keys.' }
# CallerFilePath strings affect the module ID used during room discovery.
$mappedProject = $project.Replace(',', ',,').Replace('=', '==')
$previous = $env:DOTNET_ROLL_FORWARD
try {
    $env:DOTNET_ROLL_FORWARD = 'Major'
    $response = Join-Path $output 'compile.rsp'
    # The guide's shirt travels inside the plugin. Recordings go beside it: the launcher reads no plugin over 64 MB.
    # A private folder can add files or replace them by name. Nothing from it belongs in a release.
    $folders = @("$project\assets\guide","$project\assets\clothes","$project\assets\bots","$project\assets\voices") + @($env:RETUBED_COOP_EXTRA | Where-Object { $_ })
    if ($env:RETUBED_COOP_EXTRA) { Write-Warning "Private build with files from $env:RETUBED_COOP_EXTRA. Do not publish it." }
    $files = @{}
    Get-ChildItem $folders -File | Where-Object Extension -in '.png','.wav','.txt','.zip' | ForEach-Object { $files[$_.Name] = $_ }
    Remove-Item "$output\Voices" -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory "$output\Voices" -Force | Out-Null
    $files.Values | Where-Object Extension -eq '.zip' | Copy-Item -Destination "$output\Voices"
    $extras = $files.Values | Where-Object Extension -ne '.zip' | Sort-Object Name | ForEach-Object { '-resource:"{0}",guide/{1}' -f $_.FullName, $_.Name }
    $extras = @($extras) + @(Get-ChildItem "$output\mods" -Filter '*.dll' | Sort-Object Name | ForEach-Object { '-resource:"{0}",mods/{1}' -f $_.FullName, $_.Name })
    ($refs + @($extras) + $online + ($sources | ForEach-Object { '"{0}"' -f $_ })) | Set-Content -LiteralPath $response -Encoding utf8
    & $dotnet $compiler -noconfig -nologo -nostdlib+ -deterministic+ "-pathmap:$mappedProject=/_/coop,$($epic.Replace(',', ',,').Replace('=', '=='))=/_/epic" -target:library -optimize+ -nowarn:1701,1702,1591,0649 "-out:$output\RetubedCoop.dll" "@$response"
    if ($LASTEXITCODE) { throw 'Plugin compilation failed' }
} finally {
    $env:DOTNET_ROLL_FORWARD = $previous
}
Get-Item "$output\RetubedCoop.dll"
