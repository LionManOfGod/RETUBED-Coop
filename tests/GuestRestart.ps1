[CmdletBinding()]
param([datetime]$VerifySince, [switch]$KeepEquipment)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$variables = @{
    RETUBED_COOP_TRIAL_REJOIN = 'write'
    RETUBED_COOP_TRIAL_KEEP = [int]$KeepEquipment.IsPresent
    RETUBED_COOP_TRIAL_SEED = '-2000510018'
    RETUBED_COOP_TRIAL_GUN_GRID = '1'
    RETUBED_COOP_TRIAL_DISCONNECT = '1'
}
$previous = @{}
try {
    foreach ($name in $variables.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $variables[$name])
    }
    if ($PSBoundParameters.ContainsKey('VerifySince')) {
        $started = $VerifySince
    } else {
        $started = Get-Date
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session ([guid]::NewGuid())
    }
    $logs = @()
    foreach ($role in @('Host','Guest')) {
        $sessions = @(Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" |
            Where-Object { $_.CreationTime -ge $started } | Sort-Object CreationTime)
        if ($sessions.Count -ne $(if ($role -eq 'Host') { 1 } else { 2 })) {
            throw "Unexpected $role process count."
        }
        $logs += $sessions
    }
    $required = @(
        'Reconnected to standing avatar.',
        '[Rejoin] PASS quitting original guest.',
        '[Rejoin] PASS preserved guest damage and eight drop receipts.'
    )
    if ($KeepEquipment) { $required[2] = '[Rejoin] PASS preserved guest damage and retained equipment.' }
    for ($i=0; $i -lt $logs.Count; $i++) {
        if (!(Select-String -LiteralPath $logs[$i].FullName -SimpleMatch $required[$i] -Quiet)) {
            throw "Missing $($required[$i]) in $($logs[$i].Name)"
        }
    }
    $layouts = foreach ($log in $logs) {
        $matchesInLog = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Campaign\] Generated seed=')
        if ($matchesInLog.Count -ne 1) { throw "Unexpected facility generation in $log" }
        $matchesInLog[0].Line
    }
    if (@($layouts | Sort-Object -Unique).Count -ne 1) { throw 'Restart generated a different level.' }
    $drops = @(Select-String -LiteralPath $logs[0].FullName -Pattern '^\[Disconnect\] (Restored personal|Dropped wearable).* seed=(-?\d+)')
    if ($KeepEquipment) {
        if ($drops.Count) { throw 'Retained equipment also dropped in the world.' }
        Write-Host 'PASS live guest restart with retained equipment and no host drops.'
        return
    }
    if ($drops.Count -ne 8 -or @($drops | ForEach-Object { $_.Matches[0].Groups[2].Value } | Sort-Object -Unique).Count -ne 8) {
        throw 'Expected eight distinct host drops.'
    }
    Write-Host 'PASS live host, original guest, restarted guest, identical facility and eight distinct host drops.'
} finally {
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name])
    }
}
