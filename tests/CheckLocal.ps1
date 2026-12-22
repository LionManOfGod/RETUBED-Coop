[CmdletBinding()]
param([switch]$Compatibility)
# Run from an idle desktop lab. This command does not launch a game.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
Push-Location $project
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & ./tests/LauncherSyntax.ps1
    & ./tests/PlanSelection.ps1
    & ./tests/ShortcutEvidence.ps1
    & ./tests/ColdReturnEvidence.ps1
    & ./tests/ColdRescueEvidence.ps1
    & ./tests/RepeatHandsEvidence.ps1
    & ./tests/TradeParkEvidence.ps1
    & ./tests/TradeAccountEvidence.ps1
    & ./tests/TradeReopenEvidence.ps1
    & ./tests/TradeRecoveryEvidence.ps1
    & ./tests/BundleRecoveryEvidence.ps1
    & ./tests/ThreatEvidence.ps1
    & ./tests/ThreatTwoEvidence.ps1
    & ./tests/ThreatTwoAccountEvidence.ps1
    & ./tests/HiddenNpcEvidence.ps1
    & ./tests/RescueRoomEvidence.ps1
    & ./tests/TransitDecisionEvidence.ps1
    & ./tests/StarterMeatEvidence.ps1
    & ./tests/MenuShopEvidence.ps1
    & ./tests/BlockedHandoffEvidence.ps1
    & ./tests/ShopColdEvidence.ps1
    & ./tests/PlanCommands.ps1
    & ./tests/RangeDuoEvidence.ps1
    & ./tests/ShopFailureEvidence.ps1
    & ./tests/ShopRestoreEvidence.ps1
    & ./tests/PrimerSwapEvidence.ps1
    & ./tests/HandReturnEvidence.ps1
    & ./tests/LostHostEvidence.ps1
    & ./tests/SmallRangeEvidence.ps1
    & ./tests/InfectedStarterEvidence.ps1
    & ./tests/ShuffledVendoEvidence.ps1
    & ./tests/OfficeRoomsEvidence.ps1
    & ./tests/HoardingMeatEvidence.ps1
    & ./tests/SoloGuardEvidence.ps1
    git diff --check
    if ($LASTEXITCODE) { throw 'Working tree whitespace check failed.' }
    git diff --cached --check
    if ($LASTEXITCODE) { throw 'Staged whitespace check failed.' }
    if ($Compatibility) {
        & ./tests/BuildCompatibility.ps1
    } else {
        & ./scripts/Build.ps1
    }
    & ./tests/CodecInstall.ps1
    & ./tests/ExportCoop.ps1
    & ./tests/RestoreCoop.ps1
    & ./tests/Tailnet.ps1
    dotnet run --project tests -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Protocol or loopback checks failed.' }
    $hash = (Get-FileHash -LiteralPath ./build/RetubedCoop.dll).Hash
    Write-Host "PASS local checks in $([int]$timer.Elapsed.TotalSeconds)s. Plugin SHA256 $hash"
} finally {
    Pop-Location
}
