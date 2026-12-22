# Deliver a single cell, then verify the active order in a fresh restored pair.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Threat Assessment requires the game beside ModDev.'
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
        $original = [guid]::NewGuid()
        $restored = [guid]::NewGuid()
        $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
        $env:RETUBED_COOP_TRIAL_GIVE = 'threat'
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $original
        & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $original -NewProfile $restored
        $env:RETUBED_COOP_TRIAL_GIVE = 'threat-read'
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $restored
    }
    Write-Host 'PASS Threat Assessment 1 retained the guest delivery across backup and restart.'
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_GIVE','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
