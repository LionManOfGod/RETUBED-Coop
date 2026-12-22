[CmdletBinding()]
param([switch]$FacilityShuffle)
$ErrorActionPreference = 'Stop'
$prior = $env:RETUBED_COOP_TRIAL_TRADE
try {
    $env:RETUBED_COOP_TRIAL_TRADE = '1'
    $session = [guid]::NewGuid()
    Write-Host "Trade profile $session"
    & "$PSScriptRoot/../scripts/Start-Hub.ps1" -Pair -Campaign -Session $session -FacilityShuffle:$FacilityShuffle
    $slot = "$PSScriptRoot/../build/lab/PairHost/profiles/$session/coop/slot-1"
    if (!(Test-Path -LiteralPath $slot) -or (Get-ChildItem -LiteralPath $slot -Recurse -File |
        Where-Object { $_.Name -eq 'trade.pending' -or $_.Name -like '*.account.trade' })) {
        throw 'Missing campaign slot or incomplete trade.'
    }
} finally { $env:RETUBED_COOP_TRIAL_TRADE = $prior }
