[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Session,
    [Parameter(Mandatory)][string]$HostLog,
    [ValidateRange(1,99)][int]$CampaignSlot = 1,
    [int]$Stage = 0,
    [int]$Biome = 0,
    [switch]$Wipe
)
$ErrorActionPreference = 'Stop'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$path = "$lab/PairHost/profiles/$Session/coop/slot-$CampaignSlot/run-history.json"
$runs = @(Get-Content -LiteralPath $path -Raw | ConvertFrom-Json)
if ($runs.Count -ne 1 -or $runs[0].died -ne $Wipe.IsPresent -or $runs[0].depthLevel -ne $Stage -or $runs[0].depthBiome -ne $Biome) {
    throw 'Unexpected co-op campaign history.'
}
$run = $runs[0]
$record = "biome=$($run.depthBiome) stage=$($run.depthLevel) died=$($run.died) score=$($run.score)"
foreach ($action in @('Saved','Reopened')) {
    if (@(Select-String -LiteralPath $HostLog -SimpleMatch "[History] $action run $record").Count -ne 1) {
        throw "Missing or duplicated $action history entry in $HostLog"
    }
}
if (Get-ChildItem -LiteralPath "$lab/PairGuest/profiles/$Session/coop" -Filter 'run-history.json' -Recurse -File) {
    throw 'Guest wrote a separate campaign run history.'
}
Write-Host "PASS host reopened one run $record"
