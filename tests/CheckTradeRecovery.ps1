# One serial desktop job covers the purchase, restart, extraction and two restored pairs.
[CmdletBinding()]
param([switch]$InterruptExtract, [switch]$PendingExtraction)
if ($PendingExtraction) { $InterruptExtract = $true }
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"
$install = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
if ($env:RETUBED_ROOT) { $install = (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path }
$roots = @(Get-SoloRoots -InstallRoot $install)
$check = @{}
Invoke-SoloGuard -Roots $roots -Action {
    & "$PSScriptRoot/GuestRestart.ps1" -TradePark -ColdReturn -ShortSlides -TradeExtract -InterruptExtract:$InterruptExtract -PendingExtraction:$PendingExtraction -TradeResult $check
    if (!$check.Profile -or !$check.TradeSeed) { throw 'Missing verified purchase for restart.' }
    & "$PSScriptRoot/ReopenTrade.ps1" @check
}
