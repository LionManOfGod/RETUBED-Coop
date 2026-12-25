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
$refs = Get-ChildItem "$managed\*.dll","$core\BepInEx.dll","$core\0Harmony.dll" | ForEach-Object { '-r:"{0}"' -f $_.FullName }
[Array]::Sort($refs, [StringComparer]::Ordinal)
& "$PSScriptRoot/Get-Codec.ps1"
$refs += '-r:"{0}/Concentus.dll"' -f $output
$sources = (Get-ChildItem "$project\src" -Recurse -Filter '*.cs').FullName
[Array]::Sort($sources, [StringComparer]::Ordinal)
# CallerFilePath strings affect the module ID used during room discovery.
$mappedProject = $project.Replace(',', ',,').Replace('=', '==')
$previous = $env:DOTNET_ROLL_FORWARD
try {
    $env:DOTNET_ROLL_FORWARD = 'Major'
    $response = Join-Path $output 'compile.rsp'
    # The guide's shirt and his recordings travel inside the plugin.
    # A private folder can add files or replace them by name. Nothing from it belongs in a release.
    $folders = @("$project\assets\guide","$project\assets\clothes","$project\assets\bots","$project\assets\voices") + @($env:RETUBED_COOP_EXTRA | Where-Object { $_ })
    if ($env:RETUBED_COOP_EXTRA) { Write-Warning "Private build with files from $env:RETUBED_COOP_EXTRA. Do not publish it." }
    $files = @{}
    Get-ChildItem $folders -File | Where-Object Extension -in '.png','.wav','.txt','.zip' | ForEach-Object { $files[$_.Name] = $_ }
    $extras = $files.Values | Sort-Object Name | ForEach-Object { '-resource:"{0}",guide/{1}' -f $_.FullName, $_.Name }
    ($refs + @($extras) + ($sources | ForEach-Object { '"{0}"' -f $_ })) | Set-Content -LiteralPath $response -Encoding utf8
    & $dotnet $compiler -noconfig -nologo -nostdlib+ -deterministic+ "-pathmap:$mappedProject=/_/coop" -target:library -optimize+ -nowarn:1701,1702 "-out:$output\RetubedCoop.dll" "@$response"
    if ($LASTEXITCODE) { throw 'Plugin compilation failed' }
} finally {
    $env:DOTNET_ROLL_FORWARD = $previous
}
Get-Item "$output\RetubedCoop.dll"
