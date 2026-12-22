[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid lost host installation.'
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
        $id = [guid]::NewGuid()
        $previous = @{}
        $logs = @{}
        foreach ($side in 'Host','Guest') {
            $root = "$project/build/lab/Pair$side"
            if (Test-Path -LiteralPath "$root/profiles/$id") { throw 'Invalid lost host profile reuse.' }
            if (Test-Path -LiteralPath "$root/logs") {
                foreach ($oldLog in Get-ChildItem -LiteralPath "$root/logs" -Filter 'player_*.log' -File) {
                    $previous[$oldLog.FullName] = $true
                }
            }
        }
        $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
        $env:RETUBED_COOP_TRIAL_LOST_HOST = "$id"
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $id
        foreach ($side in 'Host','Guest') {
            $fresh = @(Get-ChildItem -LiteralPath "$project/build/lab/Pair$side/logs" -Filter 'player_*.log' -File |
                Where-Object { !$previous.ContainsKey($_.FullName) })
            if ($fresh.Count -ne 1) { throw "Invalid lost host log count for $side." }
            $logs[$side] = $fresh[0].FullName
        }
        & "$PSScriptRoot/VerifyLostHost.ps1" -Profile $id -HostLog $logs.Host -GuestLog $logs.Guest
        Write-Host 'PASS active guest returned to Hub with ticket, no death or extraction and unchanged guest account.'
    }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_LOST_HOST','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
