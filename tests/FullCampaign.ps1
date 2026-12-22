[CmdletBinding()]
param([guid]$ResumeFixture, [int]$Seed = -2000510018, [switch]$FacilityShuffle, [switch]$AutoGrid,
      [switch]$VendoReplacement)
$ErrorActionPreference = 'Stop'
if ($VendoReplacement) {
    if (!$FacilityShuffle -or $ResumeFixture -or ($PSBoundParameters.ContainsKey('Seed') -and $Seed -ne 313005737)) {
        throw 'Use -VendoReplacement with -FacilityShuffle, a fresh start and seed 313005737.'
    }
    $Seed = 313005737
    . "$PSScriptRoot/VendoEvidence.ps1"
}
if ($AutoGrid -and $ResumeFixture) { throw '-AutoGrid requires a fresh run starting at stage 0.' }
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$session = [guid]::NewGuid()
$variables = @{
    RETUBED_COOP_TRIAL_NEXT = '1'
    RETUBED_COOP_TRIAL_CHAIN = '1'
    RETUBED_COOP_TRIAL_FULL = '1'
    RETUBED_COOP_TRIAL_AUTO_GRID = [int]$AutoGrid.IsPresent
    RETUBED_COOP_TRIAL_SEED = "$Seed"
    RETUBED_COOP_TRIAL_TRANSIT = $(if ($ResumeFixture) { 'read' } else { $null })
}
if ($VendoReplacement) {
    $variables.RETUBED_COOP_TRIAL_VENDO_STOCK = '1'
    $variables.RETUBED_COOP_TRIAL_VENDO_REPLACEMENT = '1'
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        if (!$variables.ContainsKey($entry.Name) -and
            $entry.Name -notin 'RETUBED_COOP_TRIAL_DRONE','RETUBED_COOP_TRIAL_GRID_LATE_DRAW') {
            $variables[$entry.Name] = $null
        }
    }
    $variables.RETUBED_COOP_TRADE_INTERRUPT = $null
    $variables.RETUBED_COOP_PURCHASE_LAB = $null
}
$prior = @{}
try {
    foreach ($name in $variables.Keys) {
        $prior[$name] = [Environment]::GetEnvironmentVariable($name)
        if ($VendoReplacement -and $null -eq $variables[$name]) { [Environment]::SetEnvironmentVariable($name,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name,$variables[$name]) }
    }
    $first = 0
    if ($ResumeFixture) {
        & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $ResumeFixture -NewProfile $session
        $folder = "$lab/PairHost/profiles/$session/coop/slot-1/transit"
        $files = @(Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Name -match '\.json(\.new)?$' })
        if ($files.Count -ne 1 -or !$files[0].Length -or
            $files[0].Name -notmatch '^([a-f0-9]{32})(?:\.([a-f0-9]{64})\.json\.new|\.json)$') {
            throw 'Expected a single complete host travel checkpoint.'
        }
        $key = [guid]::ParseExact($Matches[1],'N')
        $digest = $Matches[2]
        if ($digest -and (Get-FileHash -LiteralPath $files[0].FullName -Algorithm SHA256).Hash -ne $digest) {
            throw 'Incomplete staged host travel checkpoint.'
        }
        $saved = Get-Content -LiteralPath $files[0].FullName -Raw | ConvertFrom-Json
        if (!$saved.Host -or $key -eq [guid]::Empty -or (($digest -or $saved.Transition) -and [guid]$saved.Transition -ne $key)) {
            throw 'Host travel checkpoint does not match the transition.'
        }
        $first = $saved.Stage
        if ($first -lt 1) { throw 'Missing travel checkpoint.' }
    }
    Write-Host "Campaign profile $session first=$first"
    $proof = @{}
    if ($VendoReplacement) {
        $result = @{}
        Invoke-VendoPair -Session $session -FacilityShuffle -Result $result
        $proof.FreshLogs = $result.Logs.Name
    } else {
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -FacilityShuffle:$FacilityShuffle -Session $session -ResumeCampaign:([bool]$ResumeFixture)
    }
    & "$PSScriptRoot/VerifyCampaign.ps1" -Session $session -First $first -FacilityShuffle:$FacilityShuffle -AutoGrid:$AutoGrid @proof
    if ($VendoReplacement) {
        Confirm-VendoStock -Session $session -Pair $result.Logs -Seed $Seed -FacilityShuffle -Replacement -FullCampaign
        Write-Host 'PASS shuffled victory and VendO replacement in the same pair.'
    }
} finally {
    foreach ($name in $prior.Keys) {
        if ($null -eq $prior[$name]) { [Environment]::SetEnvironmentVariable($name,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
    }
}
