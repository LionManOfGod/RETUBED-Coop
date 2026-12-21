[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$session = [guid]::NewGuid()
$coop = "$project/build/lab/PairHost/profiles/$session/coop"
$other = New-Item -ItemType Directory -Path "$coop/slot-1" -Force
$history = Join-Path $other.FullName 'run-history.json'
$fixture = '[{"date":"2026-01-01T00:00:00Z","depthBiome":0,"depthLevel":1,"died":false,"score":1234}]'
[IO.File]::WriteAllText($history,$fixture)
$wipe = $env:RETUBED_COOP_TRIAL_WIPE
$seed = $env:RETUBED_COOP_TRIAL_SEED
try {
    $env:RETUBED_COOP_TRIAL_WIPE = '1'
    $env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
    Write-Host "Squad wipe profile $session"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session -CampaignSlot 2
    if ([IO.File]::ReadAllText($history) -cne $fixture -or @(Get-ChildItem -LiteralPath $other.FullName -Force).Count -ne 1) {
        throw 'Wipe changed a different campaign slot.'
    }
    Write-Host 'PASS squad wipe recorded in slot 2 with slot 1 untouched.'
} finally {
    $env:RETUBED_COOP_TRIAL_WIPE = $wipe
    $env:RETUBED_COOP_TRIAL_SEED = $seed
}
