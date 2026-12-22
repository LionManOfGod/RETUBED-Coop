[CmdletBinding()]
param([switch]$FacilityShuffle, [int]$Seed = -2000510018, [switch]$Replacement)
$ErrorActionPreference = 'Stop'
if ($Replacement) {
    if ($PSBoundParameters.ContainsKey('Seed') -and $Seed -ne 313005737) {
        throw 'Use the Warehouses seed 313005737 for -Replacement.'
    }
    $Seed = 313005737
    $FacilityShuffle = [switch]$true
}
$project = Split-Path -Parent $PSScriptRoot
$session = [guid]::NewGuid()
$oldTrial = $env:RETUBED_COOP_TRIAL_VENDO_STOCK
$oldReplacement = $env:RETUBED_COOP_TRIAL_VENDO_REPLACEMENT
$oldSeed = $env:RETUBED_COOP_TRIAL_SEED
try {
    $env:RETUBED_COOP_TRIAL_VENDO_STOCK = '1'
    $env:RETUBED_COOP_TRIAL_VENDO_REPLACEMENT = [int]$Replacement.IsPresent
    $env:RETUBED_COOP_TRIAL_SEED = "$Seed"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session -FacilityShuffle:$FacilityShuffle
    $logs = @{}
    foreach ($role in 'Host','Guest') {
        $log = Get-ChildItem "$project/build/lab/Pair$role/logs/player_*.log" |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $lines = Get-Content -LiteralPath $log.FullName
        if (!($lines -match "$session") -or !($lines -cmatch "^\[Campaign\] Generated seed=$Seed ") -or
            !($lines -cmatch "^\[FieldVendos\] role=$role stage=0 stations=[1-9]\d* .* unsupported=0$")) {
            throw "Missing current $role campaign and VendO census."
        }
        if ([bool]($lines -cmatch '^\[Campaign\] Facility Shuffle order=') -ne $FacilityShuffle.IsPresent) {
            throw "Unexpected Facility Shuffle state on $role."
        }
        $logs[$role] = $lines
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
    $slot = @($logs.Host -cmatch "^\[FieldVendos\] role=Host stage=0 station=\d+ id=$station port=$port .* seated=True ")
    if ($slot.Count -ne 1 -or $slot[0] -cnotmatch ' stock=\[([^\]]+)\]' -or ($Matches[1] -split ',').Count -ne $count) {
        throw 'Missing matching stocked host socket.'
    }
    Write-Host $proof[1]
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
        $prefix = "^\[FieldVendos\] role=Host stage=0 station=\d+ id=$id port="
        $stocked = @($logs.Host -cmatch "$prefix$occupied .* seated=True ")
        if (@($logs.Host -cmatch "$prefix$empty .* seated=False chip=empty$").Count -ne 1 -or
            $stocked.Count -ne 1 -or $stocked[0] -cnotmatch ' stock=\[([^\]]+)\]' -or
            ($Matches[1] -split ',').Count -ne $units) {
            throw 'The host did not have the expected empty and stocked sockets.'
        }
        Write-Host $retired[1]
    }
} finally {
    $env:RETUBED_COOP_TRIAL_VENDO_STOCK = $oldTrial
    $env:RETUBED_COOP_TRIAL_VENDO_REPLACEMENT = $oldReplacement
    $env:RETUBED_COOP_TRIAL_SEED = $oldSeed
}
