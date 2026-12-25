# Both the focused and full runs verify the exact files created by this pair.
function Get-VendoLogs([string]$Project,[hashtable]$Previous) {
    foreach ($role in 'Host','Guest') {
        $dir = "$Project/build/lab/Pair$role/logs"
        $logs = @(if (Test-Path -LiteralPath $dir) {
            Get-ChildItem -LiteralPath $dir -Filter 'player_*.log' -File
        })
        if ($null -eq $Previous) { $logs; continue }
        $fresh = @($logs | Where-Object { !$Previous.ContainsKey($_.FullName) })
        if ($fresh.Count -ne 1) { throw "Expected one fresh VendO $role log." }
        $fresh[0]
    }
}

function Assert-VendoSocket($Logs,[string]$Station,[string]$Port,[int]$Count) {
    foreach ($role in 'Host','Guest') {
        $stage = $Logs[$role]
        $row = @($stage -cmatch "^\[FieldVendos\] role=$role stage=0 station=\d+ id=$Station port=$Port ")
        $report = @($stage -cmatch "^\[FieldVendos\] role=$role stage=0 stations=")
        if ($row.Count -ne 1 -or [array]::IndexOf($stage,$row[0]) -ge [array]::IndexOf($stage,$report[0])) {
            throw "Missing unique pre-trial VendO socket for $role."
        }
        if (!$Count) {
            if ($row[0] -cnotmatch ' seated=False chip=empty$') { throw "Expected empty VendO socket for $role." }
            continue
        }
        if ($row[0] -cnotmatch ' seated=True chip=(?!empty )\S+ .* stock=\[([^\]]+)\]' -or
            ($Matches[1] -split ',').Count -ne $Count) { throw "Invalid stocked VendO socket for $role." }
        if ($role -eq 'Host') { $stock = $Matches[1] }
        elseif ($Matches[1] -cne $stock) { throw 'Different initial VendO items.' }
    }
}

function Confirm-VendoStock {
    param([guid]$Session,[IO.FileInfo[]]$Pair,[int]$Seed,[switch]$Replacement,[switch]$FacilityShuffle,[switch]$FullCampaign)
    if ($Session -eq [guid]::Empty -or $Pair.Count -ne 2) { throw 'Missing VendO session.' }
    if ($Replacement -and (!$FacilityShuffle -or $Seed -ne 313005737)) { throw 'Wrong VendO fixture.' }
    $logs = @{}
    foreach ($role in 'Host','Guest') {
        $log = $Pair[[int]($role -eq 'Guest')]
        $profile = [IO.Path]::GetFullPath("$($log.Directory.Parent.FullName)/profiles/$Session")
        $status = @(Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3)
        $lines = @(Get-Content -LiteralPath $log.FullName)
        $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
        if ($log.Directory.Parent.Name -cne "Pair$role" -or $status.Count -ne 3 -or
            $status[0] -ne $log.FullName -or $status[1] -cne 'exceptions: 0 (0 distinct)' -or $status[2] -cne 'no crash' -or
            $paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $profile" -or
            ($lines -match '^\[(Error|Fatal)\s*:\s*(Multiplayer by LionManOfGod|Facility Shuffle)\]|^\w[\w.]*Exception:')) {
            throw "Invalid VendO profile or shutdown for $role."
        }
        $levels = @($lines -cmatch '^\[Campaign\] Generated seed=')
        $order = @($lines -cmatch '^\[Campaign\] Facility Shuffle order=')
        if (!$levels.Count -or $levels[0] -cnotmatch "^\[Campaign\] Generated seed=$Seed " -or
            $order.Count -ne [int]$FacilityShuffle.IsPresent -or
            ($Replacement -and ($order[0] -cne '[Campaign] Facility Shuffle order=2,0,1,4,3,5' -or
                $levels[0] -cnotmatch '^\[Campaign\] Generated seed=313005737 level=extref://footlong\.base/FLevel_Bunker3_Warehouses rooms=[1-9]\d* layout=(?!00000000)[A-F0-9]{8}$'))) {
            throw "Invalid VendO opening route for $role."
        }
        if ($role -eq 'Host') { $opening = $levels[0] }
        elseif ($levels[0] -cne $opening) { throw 'Different VendO opening layouts.' }
        $start = [array]::IndexOf($lines,$opening)
        $next = @($lines -cmatch '^\[Facility\] Beginning level generation ')
        $end = if ($next.Count -gt 1) { [array]::IndexOf($lines,$next[1]) } else { $lines.Count }
        if ($FullCampaign -and ($next.Count -lt 2 -or [array]::IndexOf($lines,$next[0]) -ge $start -or
            $next[1] -cnotmatch '^\[Facility\] Beginning level generation of extref://footlong\.base/FLevel_Bunker1_UpperReach ' -or
            $levels.Count -lt 2 -or [array]::IndexOf($lines,$levels[1]) -le $end)) {
            throw "Invalid VendO opening stage boundary for $role."
        }
        $events = @($lines -cmatch '^\[FieldVendos\] (?!role=)')
        if ($start -ge $end -or ($role -eq 'Host' -and $events.Count) -or
            ($role -eq 'Guest' -and $events.Count -ne $(if ($Replacement) { 4 } else { 2 }))) {
            throw "Unexpected VendO trial markers for $role."
        }
        $stage = @($lines[$start..($end-1)])
        $report = @($stage -cmatch '^\[FieldVendos\] role=\w+ stage=0 stations=')
        if ($report.Count -ne 1 -or $report[0] -cnotmatch "^\[FieldVendos\] role=$role stage=0 stations=([1-9]\d*) unique=\1 ports=[1-9]\d* chips=[1-9]\d* entries=[1-9]\d* unsupported=0$" -or
            ($events.Count -and [array]::IndexOf($stage,$events[0]) -le [array]::IndexOf($stage,$report[0]))) {
            throw "Invalid stage-zero VendO census for $role."
        }
        if ($role -eq 'Host') { $totals = $report[0].Replace('role=Host','role=Guest') }
        elseif ($report[0] -cne $totals) { throw 'Different stage-zero VendO counts.' }
        $logs[$role] = $stage
    }
    $pattern = '^\[FieldVendos\] (?:Cleared|PASS restored) guest stock '
    $proof = @($logs.Guest -cmatch $pattern)
    if (($logs.Host -cmatch $pattern) -or $proof.Count -ne 2 -or
        $proof[0] -cnotmatch '^\[FieldVendos\] Cleared guest stock station=([A-F0-9]{8}) port=(\d+) items=([1-9]\d*)$') {
        throw 'Expected exactly one guest-only stock discrepancy and its repair.'
    }
    $station = $Matches[1]
    $port = $Matches[2]
    $count = [int]$Matches[3]
    if ($proof[1] -cne "[FieldVendos] PASS restored guest stock station=$station port=$port items=$count") {
        throw 'The repaired station, port or item count changed.'
    }
    Assert-VendoSocket $logs $station $port $count
    if ($Replacement) {
        $signal = '^\[FieldVendos\] (?:Signaled guest insertion|PASS suppressed guest repair) '
        $retired = @($logs.Guest -cmatch $signal)
        if (($logs.Host -cmatch $signal) -or $retired.Count -ne 2 -or
            $retired[0] -cnotmatch '^\[FieldVendos\] Signaled guest insertion station=([A-F0-9]{8}) port=(\d+) protected=(\d+) items=([1-9]\d*)$') {
            throw 'Expected one guest insertion signal and one suppressed stock update.'
        }
        $id = $Matches[1]
        $empty = $Matches[2]
        $occupied = $Matches[3]
        $units = [int]$Matches[4]
        if ($id -eq $station -or $empty -eq $occupied -or
            $retired[1] -cne "[FieldVendos] PASS suppressed guest repair station=$id port=$occupied items=$units") {
            throw 'The retired station must differ from the repaired station.'
        }
        Assert-VendoSocket $logs $id $occupied $units
        Assert-VendoSocket $logs $id $empty 0
        if ([array]::IndexOf($logs.Guest,$retired[0]) -ge [array]::IndexOf($logs.Guest,$proof[0]) -or
            [array]::IndexOf($logs.Guest,$retired[1]) -le [array]::IndexOf($logs.Guest,$proof[0])) {
            throw 'Unexpected order of guest VendO replacement signals.'
        }
        Write-Host $retired[1]
    }
    Write-Host $proof[1]
}

function Invoke-VendoPair([guid]$Session,[switch]$FacilityShuffle,[hashtable]$Result) {
    . "$PSScriptRoot/SoloGuard.ps1"
    $project = Split-Path -Parent $PSScriptRoot
    $install = Split-Path -Parent (Split-Path -Parent $project)
    if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
        throw 'VendO stock requires the game beside ModDev.'
    }
    $roots = @(Get-SoloRoots -InstallRoot $install)
    $before = @{}
    foreach ($log in Get-VendoLogs $project) { $before[$log.FullName] = $true }
    $dll = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
    try {
        Invoke-SoloGuard -Roots $roots -Action {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $Session -FacilityShuffle:$FacilityShuffle
        }
        $Result.Logs = @(Get-VendoLogs $project $before)
    } finally { $dll.Dispose() }
}
