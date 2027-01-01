[CmdletBinding()]
param([switch]$Abrupt)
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
        $watch = $null
        if ($Abrupt) {
            $env:RETUBED_COOP_TRIAL_ABRUPT_HOST = "$id"
            $hostPath = [IO.Path]::GetFullPath("$project/build/lab/PairHost/profiles/$id")
            $exe = (Resolve-Path -LiteralPath "$install/recompdata/game/RETUBED.exe").Path
            $watch = Start-Job -ArgumentList $hostPath,$exe,(Get-Date),"$project/build/lab/PairHost/logs" -ScriptBlock {
                param($hostPath,$exe,$started,$logs)
                $ErrorActionPreference = 'Stop'
                $argument = '(?:^|\s)-recomp-userdata\s+"?' + [regex]::Escape($hostPath) + '"?(?:\s|$)'
                do {
                    if ((Get-Date) -gt $started.AddMinutes(3)) { throw 'Missing host interruption marker.' }
                    Start-Sleep -Milliseconds 150
                    if (!(Test-Path -LiteralPath $logs)) { continue }
                    $ready = @(Get-ChildItem -LiteralPath $logs -Filter 'player_*.log' -File |
                        Where-Object { $_.CreationTime -ge $started -and
                            (Select-String -LiteralPath $_.FullName -SimpleMatch "user data folder (-recomp-userdata): $hostPath" -Quiet) -and
                            (Select-String -LiteralPath $_.FullName -SimpleMatch '[LostHost] Ready for abrupt host exit' -Quiet) })
                } until ($ready.Count -gt 0)
                if ($ready.Count -ne 1) { throw 'Ambiguous disposable host logs.' }
                $hosts = @(Get-CimInstance Win32_Process -Filter "Name='RETUBED.exe'" | Where-Object {
                    $_.ExecutablePath -eq $exe -and $_.CreationDate -ge $started -and $_.CommandLine -match $argument -and
                    [regex]::Matches($_.CommandLine,'(?i)(?:^|\s)-recomp-userdata\s').Count -eq 1
                })
                if ($hosts.Count -ne 1) { throw 'Expected exactly one fresh disposable host.' }
                $game = Get-Process -Id $hosts[0].ProcessId
                if ($game.Path -ne $exe -or [Math]::Abs(($game.StartTime-$hosts[0].CreationDate).TotalSeconds) -gt 0.01) {
                    throw 'Host process changed.'
                }
                Stop-Process -InputObject $game -Force
                if (!$game.WaitForExit(10000) -or !$game.HasExited) { throw 'Host did not exit.' }
                Write-Host 'PASS forced exit of the matching disposable host.'
            }
        }
        try {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $id
            if ($watch) {
                Wait-Job $watch -Timeout 5 | Out-Null
                Receive-Job $watch -ErrorAction Stop
                if ($watch.State -ne 'Completed') { throw 'Abrupt exit watcher failed.' }
            }
        } finally {
            if ($watch) { Remove-Job -Job $watch -Force }
        }
        foreach ($side in 'Host','Guest') {
            $fresh = @(Get-ChildItem -LiteralPath "$project/build/lab/Pair$side/logs" -Filter 'player_*.log' -File |
                Where-Object { !$previous.ContainsKey($_.FullName) })
            if ($fresh.Count -ne 1) { throw "Invalid lost host log count for $side." }
            $logs[$side] = $fresh[0].FullName
        }
        & "$PSScriptRoot/VerifyLostHost.ps1" -Profile $id -HostLog $logs.Host -GuestLog $logs.Guest -Abrupt:$Abrupt
        Write-Host 'PASS active guest returned to Hub with ticket, no death or extraction and unchanged guest account.'
    }
} finally {
    $plugin.Dispose()
    foreach ($name in 'RETUBED_COOP_TRIAL_ABRUPT_HOST','RETUBED_COOP_TRIAL_LOST_HOST','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
