# One serial desktop job covers the purchase, restart, extraction and two restored pairs.
[CmdletBinding()]
param([switch]$InterruptExtract, [switch]$PendingExtraction, [switch]$CheckObjectives, [switch]$ArmsOrder, [switch]$BeforeCredit, [switch]$BlockedTube)
$cutoff = @{}
if ($BlockedTube) {
    if ($BeforeCredit -or $ArmsOrder -or $PendingExtraction -or $CheckObjectives) { throw 'Use -BlockedTube separately.' }
    $cutoff.BlockedTube = $true
    $InterruptExtract = $true
}
if ($BeforeCredit) {
    if (!$ArmsOrder -or !$InterruptExtract) { throw 'Use -BeforeCredit with -ArmsOrder -InterruptExtract.' }
    $cutoff.BeforeCredit = $true
}
if ($ArmsOrder -and ($CheckObjectives -or $PendingExtraction)) { throw 'Use -ArmsOrder separately.' }
if ($PendingExtraction -and $CheckObjectives) { throw 'The pending cutoff precedes objective credit.' }
if ($PendingExtraction) { $InterruptExtract = $true }
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$install = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
if ($env:RETUBED_ROOT) { $install = (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path }
$roots = @(Get-SoloRoots -InstallRoot $install)
$check = @{}
$build = Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
# Every launch copies this DLL. Allow reads but prevent replacement between processes.
$plugin = [IO.File]::Open("$build/RetubedCoop.dll",[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
try {
    $digest = (Get-FileHash -InputStream $plugin -Algorithm SHA256).Hash
    Invoke-SoloGuard -Roots $roots -Action {
        & "$PSScriptRoot/GuestRestart.ps1" -TradePark -ColdReturn -ShortSlides -TradeExtract -InterruptExtract:$InterruptExtract -PendingExtraction:$PendingExtraction -CheckObjectives:$CheckObjectives -ArmsOrder:$ArmsOrder -TradeResult $check @cutoff
        if (!$check.Profile -or !$check.TradeSeed) { throw 'Missing verified purchase for restart.' }
        & "$PSScriptRoot/ReopenTrade.ps1" @check
    }
    foreach ($role in 'Host','Guest') {
        $copy = "$build/lab/Pair$role/BepInEx/plugins/RetubedCoop.dll"
        if ((Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash -cne $digest) {
            throw "Trade recovery $role plugin differs from the original build."
        }
    }
    Write-Host "PASS host and guest RetubedCoop.dll match the pinned build SHA256=$digest"
} finally { $plugin.Dispose() }
