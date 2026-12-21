[CmdletBinding()]
param([Parameter(Mandatory)][guid]$Session,[int]$First = 0,[switch]$Shortcut)
$ErrorActionPreference = 'Stop'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$baseline = $null
foreach ($role in @('Host','Guest')) {
    $log = Get-ChildItem "$lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "$Session" -Quiet)) {
        throw "Latest $role log does not match the trial profile."
    }
    $lines = Get-Content -LiteralPath $log.FullName
    $errorsInGame = @($lines -match '^[\w.]+Exception:').Count
    if ($errorsInGame) { Write-Warning "$role logged $errorsInGame exceptions. Review $($log.FullName) before sign-off." }
    $route = @($lines -match '^\[Route\] step=')
    $layouts = @($lines -match '^\[Campaign\] Generated seed=')
    if (!$route.Count -or $route.Count -ne $layouts.Count) { throw "Unverified $role facility layout." }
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
        $proof += "$($route[$i]) $($layouts[$i])"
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
    } elseif (Compare-Object $baseline $proof -SyncWindow 0) { throw 'Party route or layouts diverged.' }
    Write-Host "PASS $role visited $($route.Count) facilities ending at $location in $($log.Name)"
}
& "$PSScriptRoot/VerifyRunHistory.ps1" -Session $Session -HostLog $hostLog -Stage $floor -Biome $biome
Write-Host 'PASS party reached the last campaign facility and extracted together.'
