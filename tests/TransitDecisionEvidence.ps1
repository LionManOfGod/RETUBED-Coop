# Exercise the real writer checks and interruption boundary in an isolated tree.
# Both external steps are stubs. Restore stops before the recovery launch.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'transit-evidence-' + [guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName

function Test-TransitDecision([string]$Fault,[string]$Peer,[string]$Expected) {
    $state = @{ Written=$false; Restore=$false; Files=@{} }
    $failure = $null
    try { & "$fixture/tests/TravelRestart.ps1" -InterruptedPeer $Peer 6>$null }
    catch { $failure = $_.Exception.Message }
    if (!$state.Written -or $failure -cne $Expected) { throw "Unexpected $Fault result ($failure)." }
    $accepted = $Expected -ceq 'Reached simulated restore.'
    if ($state.Restore -ne $accepted) { throw "Wrong restore boundary for $Fault." }
    foreach ($side in 'Host','Guest') {
        $original = $state.Files[$side]
        $folder = Split-Path -Parent $original
        $entries = @(Get-ChildItem -LiteralPath $folder -File)
        if ($entries.Count -ne 1) { throw "Unexpected file count after $Fault." }
        $entry = $entries[0]
        if ($accepted -and $Peer -eq $side) {
            $hash = (Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash
            if ($entry.FullName -cne [IO.Path]::ChangeExtension($original,"$hash.json.new")) {
                throw "Wrong staged checkpoint for $Fault."
            }
        } elseif ($entry.FullName -cne $original) { throw "Premature interruption for $Fault." }
    }
}

try {
    $tests = [IO.Directory]::CreateDirectory("$fixture/tests").FullName
    $scripts = [IO.Directory]::CreateDirectory("$fixture/scripts").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/TravelRestart.ps1" -Destination $tests
    Set-Content -LiteralPath "$scripts/Start-Hub.ps1" -Value @'
param([switch]$Pair,[switch]$Campaign,[guid]$Session,[switch]$FacilityShuffle)
if (!$Pair -or !$Campaign -or $Session -eq [guid]::Empty -or $state.Written) { throw 'Invalid writer.' }
$key = [guid]::NewGuid()
foreach ($side in 'Host','Guest') {
    $base = "$fixture/build/lab/Pair$side"
    $logs = [IO.Directory]::CreateDirectory("$base/logs").FullName
    [IO.File]::WriteAllLines("$logs/player_test.log",[string[]]@(
        '[Carry] Saved rig instance=1','[Carry] Saved belt instance=2','[Carry] Saved weapon instance=3',
        '[Transit] Saved scores levels=1 total=0'))
    $sub = if ($side -eq 'Host') { 'slot-1/transit' } else { 'transit' }
    $dir = [IO.Directory]::CreateDirectory("$base/profiles/$Session/coop/$sub").FullName
    $data = @{ Version=3; Host=($side -eq 'Host'); Stage=1; Transition=$key.ToString()
        RescueRoomEligible=($Fault -ne 'false') }
    $fileKey = $key
    if ($side -eq $Peer) {
        switch ($Fault) {
            'missing' { $data.Remove('RescueRoomEligible') }
            'null' { $data.RescueRoomEligible = $null }
            'string' { $data.RescueRoomEligible = 'true' }
            'number' { $data.RescueRoomEligible = 1 }
            'mismatch' { $data.RescueRoomEligible = $false }
            'old' { $data.Version = 2 }
            'future' { $data.Version = 4 }
            'quoted' { $data.Version = '3' }
            'stage' { $data.Stage = 2 }
            'role' { $data.Host = !$data.Host }
            'filename' { $fileKey = [guid]::NewGuid() }
            'stale' { $fileKey = [guid]::NewGuid(); $data.Transition = $fileKey.ToString() }
        }
    }
    $state.Files[$side] = Join-Path $dir ($fileKey.ToString('N') + '.json')
    [IO.File]::WriteAllText($state.Files[$side],($data | ConvertTo-Json -Compress))
}
$state.Written = $true
'@
    Set-Content -LiteralPath "$tests/RestorePair.ps1" -Value @'
param([guid]$SourceProfile,[guid]$NewProfile)
$state.Restore = $true
throw 'Reached simulated restore.'
'@
    Test-TransitDecision true Host 'Reached simulated restore.'
    Test-TransitDecision false Guest 'Reached simulated restore.'
    foreach ($peer in 'Host','Guest') {
        foreach ($fault in 'missing','null','string','number','old','future','quoted') {
            Test-TransitDecision $fault $peer "Expected a v3 $peer checkpoint with a boolean rescue room decision."
        }
        foreach ($fault in 'stage','role','filename') {
            Test-TransitDecision $fault $peer "Unexpected $peer checkpoint stage, role or transition key."
        }
        foreach ($fault in 'mismatch','stale') {
            Test-TransitDecision $fault $peer 'Host and guest disagree on the transition or rescue room decision.'
        }
    }
    Write-Host 'PASS both v3 transit decisions and invalid snapshots before interruption.'
} finally {
    $target = Get-Item -LiteralPath $fixture
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid transit evidence directory.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
