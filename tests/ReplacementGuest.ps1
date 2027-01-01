[CmdletBinding()]
param([Parameter(Mandatory)][guid]$SourceProfile,[switch]$FacilityShuffle)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
. "$PSScriptRoot/SoloGuard.ps1"
$roots = @(Get-SoloRoots -InstallRoot (Split-Path -Parent (Split-Path -Parent $project)))
$trial = [guid]::NewGuid()
$backup = [guid]::NewGuid()
$original = @{}
$hashes = @{}
foreach ($role in 'Host','Guest') {
    $source = "$lab/Pair$role/profiles/$SourceProfile/coop"
    $folder = if ($role -eq 'Host') { "$source/slot-1/transit" } else { "$source/transit" }
    $entries = @(Get-ChildItem -LiteralPath $folder -File)
    if ($entries.Count -ne 1) { throw "Expected one $role checkpoint." }
    $entry = $entries[0]
    $data = Get-Content -LiteralPath $entry.FullName -Raw | ConvertFrom-Json
    $id = [guid]::new([IO.File]::ReadAllBytes("$source/player.id"))
    if ($id -eq [guid]::Empty -or $data.Owner -ne $id.ToString() -or $data.Host -ne ($role -eq 'Host') -or
        $data.Version -ne 4 -or $data.Stage -lt 1) { throw "Wrong $role source." }
    $original[$role] = $entry
    $hashes[$role] = (Get-FileHash -LiteralPath $entry.FullName).Hash
    if ($role -eq 'Host') {
        $snapshot = $data
        if ($snapshot.Guests.Count -ne 1 -or $snapshot.Leases.Count -lt 3) { throw 'Expected one guest with carried items.' }
    } elseif ($snapshot.Guests[0] -ne $id.ToString() -or $snapshot.Transition -ne $data.Transition -or
        $snapshot.Stage -ne $data.Stage -or $snapshot.Level -ne $data.Level -or $snapshot.LevelSeed -ne $data.LevelSeed) {
        throw 'Original party or destination mismatch.'
    }
}
& "$PSScriptRoot/RestorePair.ps1" -SourceProfile $SourceProfile -NewProfile $backup
# Only the host gets a copy. The guest starts without a profile or ticket.
$hostRoot = "$lab/PairHost/profiles/$trial"
$guestRoot = "$lab/PairGuest/profiles/$trial"
if (Test-Path -LiteralPath $guestRoot) { throw 'Expected fresh guest.' }
New-Item -ItemType Directory -Path $hostRoot | Out-Null
Copy-Item -LiteralPath "$lab/PairHost/profiles/$backup/coop" -Destination $hostRoot -Recurse
$settings = @{}
foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) { $settings[$entry.Name] = $null }
$settings.RETUBED_COOP_TRIAL_TRANSIT = 'read'
$settings.RETUBED_COOP_TRIAL_TRAVEL_HEALTH = "$trial"
$settings.RETUBED_COOP_TRIAL_REPLACEMENT = "$trial"
$old = @{}
try {
    foreach ($key in $settings.Keys) {
        $old[$key] = [Environment]::GetEnvironmentVariable($key)
        if ($null -eq $settings[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$settings[$key]) }
    }
    $started = Get-Date
    Invoke-SoloGuard -Roots $roots -Action {
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -ResumeCampaign -Session $trial -FacilityShuffle:$FacilityShuffle
    }
} finally {
    foreach ($key in $old.Keys) {
        if ($null -eq $old[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
    }
}
$replacement = [guid]::new([IO.File]::ReadAllBytes("$guestRoot/coop/player.id"))
if ($replacement -in @([guid]::Empty,[guid]$snapshot.Owner,[guid]$snapshot.Guests[0])) { throw 'Expected a replacement identity.' }
$stage = $snapshot.Stage
$staged = $original.Host.Name.EndsWith('.new')
foreach ($role in 'Host','Guest') {
    $log = Get-ChildItem "$lab/Pair$role/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $lines = Get-Content -LiteralPath $log.FullName
    $summary = Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3
    if ($log.CreationTime -lt $started -or @($lines -match "^\[Recomp\] user data folder .*Pair$role[\\/]profiles[\\/]$trial$").Count -ne 1 -or
        $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        $lines -match '^\[(Error|Fatal)|^\[Transit\] (Recovered|Resuming|Retired)|^\[Campaign\] Generated|^\[Carry\] Restored') {
        throw "Invalid $role replacement trial."
    }
    $proof = @($lines -cmatch '^\[Transit\] PASS replacement ')
    if ($proof.Count -ne 1) { throw "Expected one refusal event for $role." }
    if ($role -eq 'Host') {
        if ($proof[0] -cnotmatch "^\[Transit\] PASS replacement refused stream=([1-9]\d*) step=$stage staged=$staged sha256=$($hashes.Host)$") {
            throw 'Invalid host refusal proof.'
        }
        $peer = $Matches[1]
    } elseif ($proof[0] -cne "[Transit] PASS replacement stayed in Hub stream=$peer") { throw 'Wrong replacement stream.' }
    $file = $original[$role]
    foreach ($path in $file.FullName,$file.FullName.Replace("$SourceProfile","$backup")) {
        if ((Get-FileHash -LiteralPath $path).Hash -cne $hashes[$role]) { throw "Changed original $role checkpoint." }
    }
    Write-Host "PASS $role $($log.Name) source and backup unchanged."
}
$pending = @(Get-ChildItem "$hostRoot/coop/slot-1/transit" -File)
if ($pending.Count -ne 1 -or $pending[0].Name -cne $original.Host.Name -or
    (Get-FileHash -LiteralPath $pending[0].FullName).Hash -cne $hashes.Host) { throw 'Changed checkpoint after refusal.' }
Write-Host "PASS authenticated substitute refused at step $stage without consuming either checkpoint."
