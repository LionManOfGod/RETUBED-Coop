# One disposable interruption followed by three independent copies of the same two coins.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Store interruption requires the game beside ModDev.'
}
$roots = @(Get-SoloRoots -InstallRoot $install)
$prior = @{}
$plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
try {
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
            $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
            $prior[$entry.Name] = $entry.Value
            [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
        }
    }
    Invoke-SoloGuard -Roots $roots -Action {
        $original = [guid]::Empty
        $seen = [Collections.Generic.HashSet[guid]]::new()
        foreach ($mode in 'Scoop','Partial','Handoff') {
            $result = @{}
            $options = @{ BundleResult = $result }
            $options[$mode] = $true
            if ($mode -ne 'Scoop') { $options.ResumeFixture = $original }
            & "$PSScriptRoot/StoreRestart.ps1" @options
            if (!$result.Fixture -or [guid]$result.Fixture -eq [guid]::Empty) { throw 'Missing bundle fixture.' }
            if ($mode -eq 'Scoop') {
                $original = [guid]$result.Fixture
                [void]$seen.Add($original)
            } elseif ([guid]$result.Fixture -ne $original) { throw 'Bundle source changed.' }
            if (!$result.Recovered -or [guid]$result.Recovered -eq [guid]::Empty -or
                !$seen.Add([guid]$result.Recovered)) { throw 'Invalid bundle copy.' }
        }
    }
    Write-Host 'PASS three bundle recoveries from one interrupted pair.'
} finally {
    $plugin.Dispose()
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
