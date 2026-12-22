# Exercise only a disposable copy of the wrapper. Neither the guard nor the store launches a game.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'bundle-recovery-' + [guid]::NewGuid().ToString('N')
$sandboxRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$previousRoot = [Environment]::GetEnvironmentVariable('RETUBED_ROOT')
$extraSettings = 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB'
$originalTrials = @{}
foreach ($key in $extraSettings) { $originalTrials[$key] = [Environment]::GetEnvironmentVariable($key) }
foreach ($item in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) { $originalTrials[$item.Name] = $item.Value }

function Test-BundleWrapper([string]$Fault,[string]$Reject,[string]$Branches='Scoop Partial Handoff') {
    $bundleSteps = [Collections.Generic.List[string]]::new()
    $writerId = [guid]::NewGuid()
    $branchIds = @{ Scoop=[guid]::NewGuid(); Partial=[guid]::NewGuid(); Handoff=[guid]::NewGuid() }
    $env:RETUBED_COOP_TRIAL_PURCHASE = 'inherited'
    $env:RETUBED_COOP_TRIAL_UNKNOWN_TEST = '17'
    foreach ($key in $extraSettings) { [Environment]::SetEnvironmentVariable($key,'synthetic') }
    $message = $null
    try { $output = @(& "$scripts/CheckBundleRecovery.ps1" 6>&1) }
    catch {
        $message = $_.Exception.Message
        if (!$Reject -or $message -cne $Reject) { throw }
    }
    if ($Reject -and !$message) { throw "Expected bundle rejection for $Fault." }
    if (($bundleSteps -join ' ') -cne "roots guard $Branches finally") { throw "Wrong bundle steps for $Fault ($bundleSteps)." }
    if (!$Reject -and @([string[]]$output -ceq 'PASS three bundle recoveries from one interrupted pair.').Count -ne 1) {
        throw 'Missing bundle recovery proof.'
    }
    if ($env:RETUBED_COOP_TRIAL_PURCHASE -cne 'inherited' -or $env:RETUBED_COOP_TRIAL_UNKNOWN_TEST -cne '17') {
        throw "Inherited trial settings not restored after $Fault."
    }
    foreach ($key in $extraSettings) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'synthetic') { throw "Missing $key after $Fault." }
    }
    # A leaked pin prevents replacing the DLL after returning from any branch.
    [IO.File]::Open($bundleDll,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None).Dispose()
}

try {
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    $scripts = [IO.Directory]::CreateDirectory("$sandboxRoot/ModDev/Coop/tests").FullName
    $fakeBuild = [IO.Directory]::CreateDirectory("$sandboxRoot/ModDev/Coop/build").FullName
    $bundleDll = Join-Path $fakeBuild 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($bundleDll,[byte[]](0,7,128,255))
    Copy-Item -LiteralPath "$PSScriptRoot/CheckBundleRecovery.ps1" -Destination $scripts
    Set-Content -LiteralPath "$scripts/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $sandboxRoot) { throw 'Wrong disposable installation.' }
    $bundleSteps.Add('roots')
    'synthetic-save'
    'synthetic-vault'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'synthetic-save,synthetic-vault') { throw 'Wrong bundle guard roots.' }
    $bundleSteps.Add('guard')
    try { & $Action } finally { $bundleSteps.Add('finally') }
}
function Assert-BundlePin {
    if ($env:OS -ne 'Windows_NT') { return }
    try { [IO.File]::Open($bundleDll,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite).Dispose() }
    catch [IO.IOException] { return }
    throw 'Writable plugin during bundle recovery.'
}
'@
    Set-Content -LiteralPath "$scripts/StoreRestart.ps1" -Value @'
[CmdletBinding()]
param([switch]$Scoop,[switch]$Partial,[switch]$Handoff,[guid]$ResumeFixture,[hashtable]$BundleResult)
Assert-BundlePin
if ((Get-ChildItem Env:RETUBED_COOP_TRIAL_*) -or (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or
    (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) { throw 'Leaked inherited trial setting.' }
if ($null -eq $BundleResult -or $BundleResult.Count) { throw 'Expected an empty result table.' }
$branch = if ($Scoop) { 'Scoop' } elseif ($Partial) { 'Partial' } elseif ($Handoff) { 'Handoff' } else { throw 'Missing bundle mode.' }
if ($PSBoundParameters.Count -ne (3 - [int]$Scoop.IsPresent) -or
    ($Scoop -and $PSBoundParameters.ContainsKey('ResumeFixture')) -or (!$Scoop -and $ResumeFixture -ne $writerId)) {
    throw 'Invalid bundle branch or original writer GUID.'
}
$bundleSteps.Add($branch)
if ($Fault -eq $branch) { throw 'Synthetic store failure.' }
if ($Fault -ne 'missing' -or !$Scoop) { $BundleResult.Fixture = $writerId }
if ($Fault -eq 'changed' -and $Partial) { $BundleResult.Fixture = [guid]::NewGuid() }
$BundleResult.Recovered = $branchIds[$branch]
if ($Fault -eq 'empty' -and $Scoop) { $BundleResult.Recovered = [guid]::Empty }
if ($Fault -eq 'duplicate' -and $Handoff) { $BundleResult.Recovered = $branchIds.Partial }
if ($Fault -eq 'original' -and $Partial) { $BundleResult.Recovered = $writerId }
'@
    Test-BundleWrapper
    Test-BundleWrapper missing 'Missing bundle fixture.' 'Scoop'
    Test-BundleWrapper changed 'Bundle source changed.' 'Scoop Partial'
    Test-BundleWrapper empty 'Invalid bundle copy.' 'Scoop'
    Test-BundleWrapper duplicate 'Invalid bundle copy.'
    Test-BundleWrapper original 'Invalid bundle copy.' 'Scoop Partial'
    Test-BundleWrapper Scoop 'Synthetic store failure.' 'Scoop'
    Test-BundleWrapper Partial 'Synthetic store failure.' 'Scoop Partial'
    Test-BundleWrapper Handoff 'Synthetic store failure.'
    Write-Host 'PASS isolated bundle writer, branch identities, guard, environment and build release.'
} finally {
    if ($null -eq $previousRoot) { [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value) }
    else { $env:RETUBED_ROOT = $previousRoot }
    foreach ($item in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        if (!$originalTrials.ContainsKey($item.Name)) { [Environment]::SetEnvironmentVariable($item.Name,[NullString]::Value) }
    }
    foreach ($key in $originalTrials.Keys) {
        if ($null -eq $originalTrials[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$originalTrials[$key]) }
    }
    $target = Get-Item -LiteralPath $sandboxRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic bundle path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
