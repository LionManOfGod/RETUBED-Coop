# Fresh profiles on both launches. Transfer only the host checkpoint.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$hostLab = Join-Path $project 'build/lab/PairHost'
$write = [guid]::NewGuid()
$read = [guid]::NewGuid()
$previous = $env:RETUBED_COOP_TRIAL_FLAGS
$seed = $env:RETUBED_COOP_TRIAL_SEED
try {
    $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
    $flag = $null
    foreach ($phase in @('write','read')) {
        $env:RETUBED_COOP_TRIAL_FLAGS = $phase
        $session = $write
        if ($phase -eq 'read') {
            $session = $read
            $slot = Join-Path $hostLab "profiles/$read/coop/slot-1"
            New-Item -ItemType Directory -Path $slot | Out-Null
            Copy-Item -LiteralPath (Join-Path $hostLab "profiles/$write/coop/slot-1/WorkOrders.json.gz") -Destination $slot
        }
        Write-Host "Campaign progress $phase in disposable profile $session"
        $start = Get-Date
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session
        $log = Get-ChildItem -Path "$hostLab/logs/player_*.log" | Where-Object { $_.LastWriteTime -ge $start } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $proof = @(Select-String -LiteralPath $log.FullName -Pattern "\[Progress\] PASS $phase (\S+) native unlock\.")
        if ($proof.Count -ne 1) { throw "Missing $phase unlock proof." }
        $id = $proof[0].Matches[0].Groups[1].Value
        if ($flag -and $flag -cne $id) { throw 'Restored the wrong campaign flag.' }
        $flag = $id
    }
    Write-Host "PASS restored $flag in a fresh game process with only the host checkpoint."
} finally {
    $env:RETUBED_COOP_TRIAL_FLAGS = $previous
    $env:RETUBED_COOP_TRIAL_SEED = $seed
}
