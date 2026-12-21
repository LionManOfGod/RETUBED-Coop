[CmdletBinding()]
param([guid]$ResumeFixture, [int]$Seed = -2000510018)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$session = [guid]::NewGuid()
$variables = @{
    RETUBED_COOP_TRIAL_NEXT = '1'
    RETUBED_COOP_TRIAL_CHAIN = '1'
    RETUBED_COOP_TRIAL_FULL = '1'
    RETUBED_COOP_TRIAL_SEED = "$Seed"
    RETUBED_COOP_TRIAL_TRANSIT = $(if ($ResumeFixture) { 'read' } else { $null })
}
$prior = @{}
try {
    foreach ($name in $variables.Keys) {
        $prior[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$variables[$name])
    }
    $first = 0
    if ($ResumeFixture) {
        foreach ($role in @('Host','Guest')) {
            $profiles = "$lab/Pair$role/profiles"
            $dest = New-Item -ItemType Directory -Path "$profiles/$session"
            Copy-Item -LiteralPath "$profiles/$ResumeFixture/coop" -Destination $dest.FullName -Recurse
        }
        $saved = Get-ChildItem "$lab/PairHost/profiles/$session/coop/slot-1/transit/*.json" | Get-Content -Raw | ConvertFrom-Json
        $first = $saved.Stage
        if ($first -lt 1) { throw 'Missing travel checkpoint.' }
    }
    Write-Host "Campaign profile $session first=$first"
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $session -ResumeCampaign:([bool]$ResumeFixture)
    & "$PSScriptRoot/VerifyCampaign.ps1" -Session $session -First $first
} finally {
    foreach ($name in $prior.Keys) {
        [Environment]::SetEnvironmentVariable($name,$prior[$name])
    }
}
