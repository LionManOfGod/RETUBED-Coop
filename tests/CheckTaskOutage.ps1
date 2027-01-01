[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$install = Split-Path -Parent (Split-Path -Parent $project)
$roots = @(Get-SoloRoots -InstallRoot $install)
$prior = @{}
try {
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        $prior[$entry.Name] = $entry.Value
        [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
    }
    Invoke-SoloGuard -Roots $roots -Action {
        $id = [guid]::NewGuid()
        $slot = "$lab/PairHost/profiles/$id/coop/slot-1"
        Write-Host "Task outage profile $id"
        $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
        $env:RETUBED_COOP_TRIAL_HUB_EXIT = '1'
        $env:RETUBED_COOP_TRIAL_REWARD = '1'
        $env:RETUBED_COOP_TRIAL_TASK_OUTAGE = "$id"
        $watch = Start-Job -ArgumentList $slot,$lab,(Get-Date) -ScriptBlock {
            param($slot,$lab,$start)
            $ErrorActionPreference = 'Stop'
            function Get-RunLog($role) {
                $log = Get-ChildItem "$lab/Pair$role/logs" -Filter 'player_*.log' |
                    Where-Object { $_.CreationTime -ge $start } | Sort-Object CreationTime -Descending | Select-Object -First 1
                if ($log) {
                    $content = Get-Content -LiteralPath $log.FullName -Raw
                    if ($content -and $content.Contains($profile)) { return $content }
                }
                return ''
            }
            function Read-Completion($file) {
                $zip = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
                $reader = [IO.StreamReader]::new($zip)
                try { ($reader.ReadToEnd() | ConvertFrom-Json).Data.CompletedWorkOrdersRefs }
                finally { $reader.Dispose() }
            }
            $profile = Split-Path -Leaf (Split-Path -Parent (Split-Path -Parent $slot))
            $primary = "$slot/WorkOrders.json.gz"
            $task = 'extref://footlong.base/wo_017_fixmachinesextractloot'
            $gate = "$lab/PairGuest/profiles/$profile/task-disconnect"
            $offline = 0
            $lock = $null
            try {
                while ((Get-Date) -lt $start.AddMinutes(4)) {
                    Start-Sleep -Milliseconds 200
                    $log = Get-RunLog Host
                    if (!$lock) {
                        if (!(Test-Path -LiteralPath $primary -PathType Leaf) -or !$log -or $log -notmatch '\[Campaign\] Generated seed=-2000510018 ') { continue }
                        $lock = [IO.File]::Open($primary,'Open','Read','Read')
                        $hash = (Get-FileHash -LiteralPath $primary).Hash
                        if (@(Read-Completion $primary) -contains $task) { throw 'Task already paid before outage.' }
                        Write-Output "Locked prior checkpoint $hash"
                    }
                    if ($log -match 'Reopened co-op Hub after extraction') { throw 'Host reopened during outage.' }
                    $attempts = [regex]::Matches($log,'Waiting for host task storage').Count
                    if (!$attempts) { continue }
                    if (!(Test-Path -LiteralPath $gate)) { [IO.File]::WriteAllText($gate,'disconnect') }
                    $guestLog = Get-RunLog Guest
                    if ($guestLog -match 'Reopened co-op Hub after extraction') { throw 'Guest reconnected too soon.' }
                    if ($guestLog -notmatch 'Guest socket closed during pending task save') { continue }
                    if (!$offline) { $offline = $attempts }
                    if ($attempts -lt $offline + 2) { continue }
                    if ((Get-FileHash -LiteralPath $primary).Hash -ne $hash -or
                        @(Read-Completion $primary) -contains $task) { throw 'Prior checkpoint changed.' }
                    $pending = @(Get-ChildItem -LiteralPath $slot -Filter 'WorkOrders.pending*' -File)
                    if ($pending.Count -ne 1 -or @((Read-Completion $pending[0].FullName) -ceq $task).Count -ne 1) {
                        throw 'Missing completed native task in pending checkpoint.'
                    }
                    $lock.Dispose()
                    $lock = $null
                    $until = (Get-Date).AddSeconds(15)
                    while ((Get-RunLog Host) -notmatch 'Host task checkpoint saved after retry') {
                        if ((Get-Date) -ge $until) { throw 'Host did not recover before reconnect.' }
                        Start-Sleep -Milliseconds 200
                    }
                    if (@((Read-Completion $primary) -ceq $task).Count -ne 1) { throw 'Recovered task missing.' }
                    [IO.File]::WriteAllText("$gate.resume",'resume')
                    Write-Output 'PASS guest disconnected across two further blocked saves, unchanged primary and one recovered completion.'
                    return
                }
                throw 'Task outage did not reach the Hub retries.'
            } finally { if ($lock) { $lock.Dispose() } }
        }
        try {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $id
            Receive-Job -Job $watch -Wait -ErrorAction Stop
        } finally {
            Stop-Job -Job $watch
            Remove-Job -Job $watch
        }
        $log = Get-ChildItem "$lab/PairHost/logs" -Filter 'player_*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $lines = Get-Content -LiteralPath $log.FullName
        if (@($lines -cmatch '^\[Orders\] Host task checkpoint saved after retry\.').Count -ne 1 -or
            @($lines -cmatch '^\[Orders\] Full payout players=2 items=0 money=0 XP=100$').Count -ne 1 -or
            (Get-ChildItem -LiteralPath $slot -Filter 'WorkOrders.pending*')) { throw 'Unexpected checkpoint or payment count.' }
        [Environment]::SetEnvironmentVariable('RETUBED_COOP_TRIAL_TASK_OUTAGE',[NullString]::Value)
        foreach ($round in 1,2) {
            $copy = $null
            & "$PSScriptRoot/ReopenRewards.ps1" -PaidProfile $id -CheckFacilityTasks 6>&1 | ForEach-Object {
                if ([string]$_ -match '^Reopening paid campaign on fresh profile ([0-9a-f-]{36})$') { $copy = [guid]$Matches[1] }
                $_
            }
            if (!$copy) { throw 'Missing reopened profile.' }
            $id = $copy
        }
        Write-Host 'PASS task save outage and two consecutive reopens.'
    }
} finally {
    foreach ($key in 'SEED','HUB_EXIT','REWARD','TASK_OUTAGE') { [Environment]::SetEnvironmentVariable("RETUBED_COOP_TRIAL_$key",[NullString]::Value) }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
