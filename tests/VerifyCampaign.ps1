[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Session,
    [int]$First = 0,
    [switch]$Shortcut,
    # Optional historical host and guest log names, in that order.
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs
)
$ErrorActionPreference = 'Stop'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$baseline = $null
foreach ($role in @('Host','Guest')) {
    $folder = "$lab/Pair$role/logs"
    if ($ReplayLogs) {
        $log = Get-Item -LiteralPath (Join-Path $folder $ReplayLogs[[int]($role -eq 'Guest')])
    } else {
        $log = Get-ChildItem "$folder/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    }
    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "$Session" -Quiet)) {
        throw "$role log does not match the trial profile."
    }
    $lines = Get-Content -LiteralPath $log.FullName
    $errorsInGame = @($lines -match '^[\w.]+Exception:').Count
    if ($errorsInGame) { Write-Warning "$role logged $errorsInGame exceptions. Review $($log.FullName) before sign-off." }
    $route = @($lines -match '^\[Route\] step=')
    $records = @($lines -match '^(\[Route\] step=|\[Campaign\] (Doors=|Generated seed=))')
    if (!$route.Count -or $records.Count -ne 3 * $route.Count) { throw "Unverified $role facility layout." }
    if ($Shortcut) {
        if ($First -ne 0 -or $route.Count -ne 5 -or $route[1] -notmatch 'biome=0 floor=2 .*Warehouses$' -or
            @($lines -match '^\[Campaign\] PASS alternate route 0/2 .*Warehouses$').Count -ne 1 -or
            ($role -eq 'Host' -and @($lines -match '^\[CardTrial\] PASS guest keycard rejected then accepted once').Count -ne 1)) {
            throw "Missing guest shortcut to Warehouses in $role."
        }
    }
    $proof = @()
    $locations = @{}
    for ($i=0; $i -lt $route.Count; $i++) {
        if ($route[$i] -notmatch '^\[Route\] step=(\d+) count=(\d+) biome=(\d+) floor=(\d+) last=(True|False) level=(.+)$') {
            throw "Invalid route record in $role."
        }
        $step = [int]$Matches[1]
        $count = [int]$Matches[2]
        $biome = [int]$Matches[3]
        $floor = [int]$Matches[4]
        $last = $Matches[5] -eq 'True'
        $level = $Matches[6]
        $door = $records[3*$i+1]
        $layout = $records[3*$i+2]
        # Older logs omit multi. Keep the whole line in the proof so a
        # peer missing that field or reporting another count cannot pass.
        if ($records[3*$i] -cne $route[$i] -or
            $door -cnotmatch '^\[Campaign\] Doors=(\d+) controls=(\d+)(?: multi=(\d+))?$' -or
            [int]$Matches[3] -gt [int]$Matches[1] -or 2 * [int]$Matches[3] -gt [int]$Matches[2]) {
            throw "Invalid $role door table at step $step."
        }
        if ($layout -cnotmatch '^\[Campaign\] Generated seed=-?\d+ level=(.+) rooms=[1-9]\d* layout=([0-9A-F]{8})$' -or
            $Matches[1] -cne $level -or $Matches[2] -eq '00000000') {
            throw "Invalid $role facility fingerprint at step $step."
        }
        $location = "$biome/$floor"
        if ($Shortcut -and ($biome -ne 0 -or $floor -ne ($i+[int]($i -gt 0)))) { throw "Wrong shortcut stage at $step." }
        if ($step -ne $First+$i -or $count -ne $First+$route.Count+[int]$Shortcut.IsPresent -or $locations.ContainsKey($location) -or
            $last -ne ($i -eq $route.Count-1)) { throw "Skipped or repeated $role stage $step at $location." }
        $locations[$location] = $true
        if ($step -gt 0 -and @($lines -like "*PASS whole party reached next facility step=$step *").Count -ne 1) {
            throw "Missing arrival for $role at step $step."
        }
        if (!$last -and @($lines -match "^\[Transit\] Saved scores levels=$($step+1) ").Count -ne 1) {
            throw "Missing $role score checkpoint at step $step."
        }
        $proof += "$($route[$i]) $door $layout"
    }
    $transitions = $route.Count-1
    if (@($lines -match '^\[Transit\] Saved scores').Count -ne $transitions -or
        @($lines -match 'PASS party extracted to Hub with full health and private stash').Count -ne 1) {
        throw "Missing $role scoreboard or extraction."
    }
    if ($role -eq 'Host') {
        $baseline = $proof
        $hostLog = $log.FullName
        $gear = $null
        $starter = $null
        $stage = -1
        $seen = @()
        foreach ($line in $lines) {
            if ($line -match '^\[Route\] step=(\d+) ') {
                $stage = [int]$Matches[1]
                $seen = @()
            } elseif ($line -match '^\[Carry\] Restored .* content=(.+ instance=-?\d+)$') {
                $seen += $Matches[1]
                if ($stage -eq 0) { $starter = $Matches[1] }
            } elseif ($line -match '^\[Campaign\] PASS whole party reached next facility step=(\d+) ') {
                if ($stage -ne [int]$Matches[1] -or $seen.Count -ne 3 -or
                    @($seen | Sort-Object -Unique).Count -ne 3 -or ($starter -and $starter -notin $seen)) {
                    throw "Incomplete or duplicated shared gear at step $stage."
                }
                if ($gear -and (Compare-Object $gear $seen)) { throw "Shared item identities changed at step $stage." }
                $gear = $seen
            }
        }
        if (!$First -and !$starter) { throw 'Missing starter weapon.' }
    } elseif (Compare-Object $baseline $proof -SyncWindow 0 -CaseSensitive) { throw 'Party route or layouts diverged.' }
    Write-Host "PASS $role visited $($route.Count) facilities ending at $location in $($log.Name)"
}
& "$PSScriptRoot/VerifyRunHistory.ps1" -Session $Session -HostLog $hostLog -Stage $floor -Biome $biome
Write-Host 'PASS party reached the last campaign facility and extracted together.'
