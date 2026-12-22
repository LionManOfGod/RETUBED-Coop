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
. "$PSScriptRoot/VendoEvidence.ps1"
$session = [guid]::NewGuid()
$result = @{}
$prior = @{}
try {
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
            $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
            $prior[$entry.Name] = $entry.Value
            [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
        }
    }
    $env:RETUBED_COOP_TRIAL_VENDO_STOCK = '1'
    $env:RETUBED_COOP_TRIAL_VENDO_REPLACEMENT = [int]$Replacement.IsPresent
    $env:RETUBED_COOP_TRIAL_SEED = "$Seed"
    Invoke-VendoPair -Session $session -FacilityShuffle:$FacilityShuffle -Result $result
    Confirm-VendoStock -Session $session -Pair $result.Logs -Seed $Seed -Replacement:$Replacement -FacilityShuffle:$FacilityShuffle
} finally {
    foreach ($name in 'RETUBED_COOP_TRIAL_VENDO_STOCK','RETUBED_COOP_TRIAL_VENDO_REPLACEMENT','RETUBED_COOP_TRIAL_SEED') {
        [Environment]::SetEnvironmentVariable($name,[NullString]::Value)
    }
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
