# Run one large range pair with the kit restart, penalties and two shooters.
[CmdletBinding()]
param([switch]$Reverse)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = if ($env:RETUBED_ROOT) { (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path }
    else { Split-Path -Parent (Split-Path -Parent $project) }
$roots = @(Get-SoloRoots -InstallRoot $install)
$id = [guid]::NewGuid()
$settings = @{
    RETUBED_COOP_RANGE = 'large'
    RETUBED_COOP_TRIAL_SANDBOX = '1'
    RETUBED_COOP_TRIAL_KIT = '1'
    RETUBED_COOP_TRIAL_KIT_RESTART = '1'
    RETUBED_COOP_TRIAL_KIT_REVERSE = [int]$Reverse.IsPresent
    RETUBED_COOP_TRIAL_PENALTIES = '1'
    RETUBED_COOP_TRIAL_SHARED_RANGE = '1'
    RETUBED_COOP_TRIAL_DUO = "$id"
}
$prior = @{}
$plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
try {
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
            $entry.Name -in 'RETUBED_COOP_RANGE','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
            $prior[$entry.Name] = $entry.Value
            [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
        }
    }
    foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,$settings[$key]) }
    Invoke-SoloGuard -Roots $roots -Action {
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $id
    }
} finally {
    $plugin.Dispose()
    foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
}
