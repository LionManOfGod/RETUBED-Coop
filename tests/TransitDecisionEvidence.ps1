# Exercise the real writer checks and interruption boundary in an isolated tree.
# Both external steps are stubs. Restore stops before the recovery launch.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'transit-evidence-' + [guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName

function Test-TransitDecision([string]$Fault,[string]$Peer,[string]$Expected,[int]$FixtureMask=31) {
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
    $pathId = if ($Fault -eq 'staleHost' -and $side -eq 'Host') { [guid]::NewGuid() } else { $Session }
    $streamKey = if ($Fault -eq 'staleKey') { [guid]::NewGuid() } else { $key }
    [IO.File]::WriteAllLines("$logs/player_test.log",[string[]]@(
        "[Recomp] user data folder (-recomp-userdata): $base/profiles/$pathId"
        "Other line includes $Session"
        if ($side -eq 'Host') {
            "[Transit] Trial streams step=1 key=$($streamKey.ToString('N')) host=$('A'*32) guest=$('B'*32) leases=3 applied=$($Fault -eq 'wrongApplied')"
        }
        '[Carry] Saved rig instance=1','[Carry] Saved belt instance=2','[Carry] Saved weapon instance=3',
        '[Transit] Saved scores levels=1 total=0'))
    $sub = if ($side -eq 'Host') { 'slot-1/transit' } else { 'transit' }
    $dir = [IO.Directory]::CreateDirectory("$base/profiles/$Session/coop/$sub").FullName
    $data = @{ Version=4; Host=($side -eq 'Host'); Stage=1; Transition=$key.ToString()
        RoomEligibility=$FixtureMask; RescueRoomEligible=($FixtureMask % 2 -eq 1) }
    $fileKey = $key
    if ($side -eq $Peer) {
        switch ($Fault) {
            'missing' { $data.Remove('RescueRoomEligible') }
            'null' { $data.RescueRoomEligible = $null }
            'string' { $data.RescueRoomEligible = 'true' }
            'number' { $data.RescueRoomEligible = 1 }
            'inconsistent' { $data.RescueRoomEligible = !$data.RescueRoomEligible }
            'maskMissing' { $data.Remove('RoomEligibility') }
            'maskNull' { $data.RoomEligibility = $null }
            'maskString' { $data.RoomEligibility = '31' }
            'maskBool' { $data.RoomEligibility = $true }
            'maskFraction' { $data.RoomEligibility = 1.5 }
            'maskNegative' { $data.RoomEligibility = -1 }
            'sizeOverflow' { $data.RoomEligibility = 992; $data.RescueRoomEligible = $false }
            'raidBits' { $data.RoomEligibility = 65536; $data.RescueRoomEligible = $false }
            'maskOverflow' { $data.RoomEligibility = 32; $data.RescueRoomEligible = $false }
            'merchantMismatch' { $data.RoomEligibility = 29 }
            'rescueMismatch' { $data.RoomEligibility = 30; $data.RescueRoomEligible = $false }
            'old' { $data.Version = 3 }
            'future' { $data.Version = 5 }
            'quoted' { $data.Version = '4' }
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
    foreach ($value in 0,1,2,4,8,16,30,31,160,960,32095,65503) {
        $interrupted = if ($value % 2) { 'Host' } else { 'Guest' }
        Test-TransitDecision valid $interrupted 'Reached simulated restore.' $value
    }
    foreach ($peer in 'Host','Guest') {
        $invalid = "Expected a v4 $peer checkpoint with a five-bit room mask and matching rescue boolean."
        Test-TransitDecision inconsistent $peer $invalid 30
        foreach ($fault in 'missing','null','string','number','old','future','quoted','inconsistent',
            'maskMissing','maskNull','maskString','maskBool','maskFraction','maskNegative','maskOverflow','sizeOverflow','raidBits') {
            Test-TransitDecision $fault $peer $invalid
        }
        foreach ($fault in 'stage','role','filename') {
            Test-TransitDecision $fault $peer "Unexpected $peer checkpoint stage, role or transition key."
        }
        foreach ($fault in 'merchantMismatch','rescueMismatch','stale') {
            Test-TransitDecision $fault $peer 'Host and guest disagree on the transition or room eligibility mask.'
        }
    }
    foreach ($fault in 'staleHost','staleKey','wrongApplied') {
        Test-TransitDecision $fault Host 'Missing unique trial stream evidence.'
    }
    # Extract the reader assertion only. Never execute the real pair launcher.
    $errors = $null
    $tree = [Management.Automation.Language.Parser]::ParseFile("$tests/TravelRestart.ps1",[ref]$null,[ref]$errors)
    if ($errors) { throw $errors[0] }
    $reader = $tree.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq 'Assert-TravelReader'},$false)
    . ([scriptblock]::Create($reader.Extent.Text))
    foreach ($role in 'Host','Guest') {
        $readerKey = [guid]::NewGuid()
        $readerId = [guid]::NewGuid()
        $profile = "$fixture/build/lab/Pair$role/profiles/$readerId"
        $snapshot = @{ Seed=-2000510018; Level='extref://footlong.base/level'; LevelSeed=123; Leases=@() }
        if ($role -eq 'Host') { $snapshot.Leases = @(1,2,3) }
        $count = $snapshot.Leases.Length
        foreach ($staged in $true,$false) {
            $guard = '[Transit] PASS refused withdrawal, listing and sale before recovery.'
            $promotion = "[Transit] Recovered verified staged checkpoint step=2 host=$($role -eq 'Host')"
            $trace = @(
                "[Recomp] user data folder (-recomp-userdata): $profile"
                if ($role -eq 'Host') { $guard }
                if ($staged) { $promotion }
                "[Transit] Resuming $($readerKey.ToString('N')) step=2 seed=-2000510018 destination=extref://footlong.base/level levelSeed=123 leases=$count"
                '[Transit] Retired checkpoint after layout agreement.'
            )
            $arguments = @{ Role=$role; Key=$readerKey; Stage=2; ProfilePath=$profile; Snapshot=$snapshot; Staged=$staged }
            Assert-TravelReader @arguments -Lines $trace
            $windows = $trace.Clone()
            $windows[0] = $windows[0].Replace('/','\')
            Assert-TravelReader @arguments -Lines $windows
            foreach ($fault in 'key','step','seed','level','levelSeed','leases','stale','role','path','late',
                              'duplicate','missing','wrongGuard','wrongPromotion','extraResume','extraRetirement') {
                $bad = $trace.Clone()
                switch ($fault) {
                    'key' { $bad[-2] = $bad[-2].Replace($readerKey.ToString('N'),[guid]::NewGuid().ToString('N')) }
                    'step' { $bad[-2] = $bad[-2].Replace('step=2','step=21') }
                    'seed' { $bad[-2] = $bad[-2].Replace('-2000510018','98765') }
                    'level' { $bad[-2] = $bad[-2].Replace('/level','/old') }
                    'levelSeed' { $bad[-2] = $bad[-2].Replace('123 leases','124 leases') }
                    'leases' { $bad[-2] += '0' }
                    'stale' { $bad[0] += '-old'; $bad += "Other log contains $readerId" }
                    'role' { $bad[0] = $bad[0].Replace("Pair$role",'PairOther') }
                    'path' { $bad[0] = $bad[0].Replace('/build/','/another/') }
                    'late' { $bad[-2],$bad[-1] = $bad[-1],$bad[-2] }
                    'duplicate' { $bad += $bad[0] }
                    'missing' { $bad[0] = "Other log contains $readerId" }
                    'wrongGuard' { if ($role -eq 'Host') { $bad[1] = 'missing' } else { $bad += $guard } }
                    'wrongPromotion' { if ($staged) { $bad[-3] = 'missing' } else { $bad += $promotion } }
                    'extraResume' { $bad += $bad[-2] }
                    'extraRetirement' { $bad += $bad[-1] }
                }
                try { Assert-TravelReader @arguments -Lines $bad }
                catch {
                    if ($_.Exception.Message -notlike "Invalid $role travel reader *") { throw }
                    continue
                }
                throw "Accepted $role reader fault $fault with staged=$staged."
            }
        }
    }
    Write-Host 'PASS exact transit reader profiles, checkpoints, guards, promotion and retirement.'
    $probe = @{
        Key=[guid]::NewGuid(); Hash=('A' * 64); Mask=31; Stage=2; Profile=[guid]::NewGuid()
    }
    $key = $probe.Key.ToString('N')
    $proof = @(
        "[Recomp] user data folder (-recomp-userdata): $fixture/build/lab/PairGuest/profiles/$($probe.Profile)"
        "[Transit] PASS staged guest rejected mask=15 kept=31 key=$key sha=$($probe.Hash)"
        '[Transit] Recovered verified staged checkpoint step=2 host=False'
        "[Transit] Resuming $key step=2 seed=123 destination=level levelSeed=456 leases=0"
        '[Transit] Retired checkpoint after layout agreement.'
    )
    & "$PSScriptRoot/VerifyTransitReplay.ps1" @probe -Lines $proof
    $packed = $proof.Clone()
    $packed[1] = $packed[1].Replace('mask=15 kept=31','mask=32079 kept=32095')
    $packedProbe = $probe.Clone()
    $packedProbe.Mask = 32095
    & "$PSScriptRoot/VerifyTransitReplay.ps1" @packedProbe -Lines $packed
    foreach ($fault in 'wrongMask','wrongSaved','wrongHash','wrongKey','wrongProfile','missing','duplicate','late','host','earlyRetire') {
        $bad = $proof.Clone()
        switch ($fault) {
            'wrongMask' { $bad[1] = $bad[1].Replace('mask=15','mask=30') }
            'wrongSaved' { $bad[1] = $bad[1].Replace('kept=31','kept=30') }
            'wrongHash' { $bad[1] += 'A' }
            'wrongKey' { $bad[3] = $bad[3].Replace($key,[guid]::NewGuid().ToString('N')) }
            'wrongProfile' { $bad[0] += '-stale' }
            'missing' { $bad[1] = 'missing' }
            'duplicate' { $bad += $bad[1] }
            'late' { $bad[1],$bad[2] = $bad[2],$bad[1] }
            'host' { $bad[2] = $bad[2].Replace('False','True') }
            'earlyRetire' { $bad[3],$bad[4] = $bad[4],$bad[3] }
        }
        try { & "$PSScriptRoot/VerifyTransitReplay.ps1" @probe -Lines $bad }
        catch {
            if ($_.Exception.Message -cne 'Invalid staged guest replay evidence.') { throw }
            continue
        }
        throw "Accepted bad guest replay evidence for $fault."
    }
    Write-Host 'PASS v4 transit masks, rescue booleans and invalid snapshots before interruption.'
} finally {
    $target = Get-Item -LiteralPath $fixture
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid transit evidence directory.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
