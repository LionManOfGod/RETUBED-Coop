# Synthetic log replay only. Never consult the game or any saved profile.
$ErrorActionPreference = 'Stop'
$build = Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
$fixture = New-Item -ItemType Directory -Path (Join-Path $build "cold-proof-$([guid]::NewGuid())")
$paths = foreach ($name in 'host','writer','reader') { Join-Path $fixture.FullName "$name.log" }
$original = [guid]::NewGuid()
$fresh = [guid]::NewGuid()
$info = '[Info   :Multiplayer by LionManOfGod] [Rejoin]'
$profileLine = '[Recomp] user data folder (-recomp-userdata): C:\Synthetic'
$pistol = 'token=1 content=11 seed=-12 chamber=13 fired=False magazine=14 magSeed=-15 rounds=3 live=3 mount=16 mountSeed=17'
$resume = "$info PASS live facility tracking resumed."
$coverage = '[PortTest] gap coverage final: 0 sites, 0 hits'
$short = "$info Shortened four startup waits for the replacement guest."
$server = @("$profileLine\PairHost\profiles\$original", "$info fresh process gapMs=29999 routes=1", $resume)
$writer = @(
    "$profileLine\PairGuest\profiles\$original"
    "$info Saved guest return ticket."
    "[Rejoin] original pistol $pistol"
    "$info PASS quitting original guest."
)
$reader = @(
    "$profileLine\PairGuest\profiles\$fresh"
    '[Loading] Waiting for Platform'
    '[Loading] Loading content'
    '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Hub'
    "$info Restored guest position and health."
    '[Rejoin] Retained magazine token=2 content=14 seed=21 carrier=2 ammo=13 rounds=5 live=5'
    '[Rejoin] Retained magazine token=3 content=14 seed=22 carrier=4 ammo=13 rounds=2 live=2'
    "[Rejoin] PASS retained pistol $pistol"
    "$info PASS preserved guest damage and retained equipment."
    $resume
)

function Assert-ColdEvidence {
    param([string]$Reject, [string[]]$HostLog=$server, [string[]]$WriterLog=$writer,
        [string[]]$ReaderLog=$reader, [switch]$ShortSlides, [switch]$Overlap, [switch]$Crash, [switch]$ExpiredHost,
        [switch]$Interrupted, [switch]$Late, [int]$SkipCoverage=-1)
    $samples = $HostLog,$WriterLog,$ReaderLog
    for ($i=0; $i -lt 3; $i++) {
        $path = $paths[$i]
        $lines = $samples[$i]
        if ($i -ne $SkipCoverage) { $lines += $coverage }
        Set-Content -LiteralPath $path -Value $lines
        $result = if ($Crash -and $i -eq 2) { 'crash' } else { 'no crash' }
        Set-Content -LiteralPath "$path.summary.txt" -Value @($path,'exceptions: 0 (0 distinct)',$result)
    }
    # Control both sides of shutdown without depending on wall-clock test speed.
    $start = [IO.File]::GetCreationTimeUtc($paths[2])
    $hostEnd = if ($ExpiredHost) { $start.AddSeconds(-1) } else { $start.AddSeconds(5) }
    [IO.File]::SetLastWriteTimeUtc($paths[0],$hostEnd)
    [IO.File]::SetLastWriteTimeUtc($paths[1],$start.AddSeconds(-4))
    $end = if ($Overlap) { $start.AddSeconds(2) } else { $start.AddSeconds(-2) }
    [IO.File]::SetLastWriteTimeUtc("$($paths[1]).summary.txt",$end)
    $logs = foreach ($path in $paths) { Get-Item -LiteralPath $path }
    try { & "$PSScriptRoot/ColdReturnProof.ps1" -Logs $logs -ShortSlides:$ShortSlides -Interrupted:$Interrupted -Late:$Late 6>$null }
    catch {
        if (!$Reject -or !$_.Exception.Message.StartsWith($Reject)) { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid evidence. Expected '$Reject'." }
}

try {
    Assert-ColdEvidence
    Assert-ColdEvidence -HostLog ($server -replace 'gapMs=29999','gapMs=3000')
    Assert-ColdEvidence 'Cold return outside grace' -HostLog ($server -replace 'gapMs=29999','gapMs=30000')
    Assert-ColdEvidence 'Cold return outside grace' -HostLog ($server -replace 'gapMs=29999','gapMs=2999')
    Assert-ColdEvidence 'Expected one fresh process' -HostLog ($server -replace 'routes=1','routes=0')
    Assert-ColdEvidence 'Expected matching original' -WriterLog ($writer -replace "$original","$fresh")
    Assert-ColdEvidence 'Expected matching original' -ReaderLog ($reader -replace "$fresh","$original")
    Assert-ColdEvidence 'Missing exact Guest profile' -ReaderLog ($reader -replace 'PairGuest','PairHost')
    Assert-ColdEvidence 'Original guest shutdown' -Overlap
    Assert-ColdEvidence 'Guest processes must belong' -ExpiredHost
    Assert-ColdEvidence 'Unclean cold return' -Crash
    Assert-ColdEvidence 'Incomplete ticket' -WriterLog ($writer -notmatch 'quitting original')
    Assert-ColdEvidence 'Host transferred' -HostLog ($server + '[Disconnect] Restored personal M1911A1 seed=-12')

    Assert-ColdEvidence -ShortSlides -ReaderLog (@($short) + $reader)
    Assert-ColdEvidence 'Startup timing' -ShortSlides
    Assert-ColdEvidence 'Startup timing' -ReaderLog (@($short) + $reader)
    Assert-ColdEvidence 'Startup timing' -ShortSlides -WriterLog ($writer + $short) -ReaderLog (@($short) + $reader)
    Assert-ColdEvidence 'Missing, repeated' -ShortSlides -ReaderLog ($reader + $short)

    Assert-ColdEvidence 'Cold restart changed' -ReaderLog ($reader -replace 'mountSeed=17','mountSeed=18')
    Assert-ColdEvidence 'Cold restart changed' -WriterLog ($writer -replace 'rounds=3','rounds=2') -ReaderLog ($reader -replace 'rounds=3','rounds=2')
    Assert-ColdEvidence 'Missing retained rig' -ReaderLog ($reader -notmatch 'carrier=4')
    Assert-ColdEvidence 'Unexpected spare' -ReaderLog ($reader -replace 'seed=22','seed=21')
    Assert-ColdEvidence 'Unexpected spare' -ReaderLog ($reader -replace 'token=3','token=1')
    Assert-ColdEvidence 'Unexpected spare' -ReaderLog ($reader -replace 'rounds=5 live=5','rounds=4 live=4')
    Assert-ColdEvidence 'Unexpected spare' -ReaderLog ($reader -replace 'live=2','live=1')

    # The same clean process boundary switches to transfers at exactly 30 seconds.
    $transfers = @(
        '[Disconnect] Restored personal M1911A1_7rd_Magazine seed=21 chamber= rounds=5 mounts='
        '[Disconnect] Restored personal M1911A1 seed=-12 chamber=13 rounds=3 mounts=1'
        '[Disconnect] Restored personal M1911A1_7rd_Magazine seed=22 chamber= rounds=2 mounts='
        '[Disconnect] Restored personal MetalContainer_Small seed=-23 chamber= rounds= mounts='
        '[Disconnect] Dropped wearable slot=0 item=SosigHeadwear_HardHat seed=24'
        '[Disconnect] Dropped wearable slot=2 item=OperatorLightRig seed=-25'
        '[Disconnect] Dropped wearable slot=3 item=Belt_Tac_Rookie seed=26'
        '[Disconnect] Dropped wearable slot=4 item=SosigBackpack_Bandito seed=27'
    )
    $lateGap = "$info fresh process gapMs=30000 routes=1"
    $lateHost = @($server[0]) + $transfers + @($lateGap,$resume)
    $lateGuest = @($short) + $reader[0..4] + @(
        '[Rejoin] Restored private gear count=0 loose=0'
        "$info PASS preserved guest damage and eight drop receipts."
        $resume
    )
    $lateMode = @{ Late=$true; ShortSlides=$true }
    $gearError = 'Late return changed or retained transferred gear'
    $transferError = 'Missing, duplicate or delayed transfer'
    Assert-ColdEvidence @lateMode -HostLog $lateHost -ReaderLog $lateGuest
    Assert-ColdEvidence @lateMode -HostLog ($lateHost -replace 'gapMs=30000','gapMs=42991') -ReaderLog $lateGuest
    Assert-ColdEvidence 'Invalid late return' @lateMode -HostLog ($lateHost -replace 'gapMs=30000','gapMs=29999') -ReaderLog $lateGuest
    Assert-ColdEvidence 'Cold return outside grace' -ShortSlides -HostLog $lateHost -ReaderLog $lateGuest
    Assert-ColdEvidence 'Incomplete ticket' @lateMode -HostLog $lateHost -ReaderLog ($lateGuest -notmatch 'eight drop')
    Assert-ColdEvidence 'Incomplete ticket' @lateMode -HostLog $lateHost -ReaderLog ($lateGuest + $lateGuest[-2])
    Assert-ColdEvidence $gearError @lateMode -HostLog ($lateHost -cne $transfers[7]) -ReaderLog $lateGuest
    Assert-ColdEvidence $gearError @lateMode -HostLog ($lateHost + $transfers[7]) -ReaderLog $lateGuest
    Assert-ColdEvidence $transferError @lateMode -HostLog ($lateHost -replace 'seed=27','seed=26') -ReaderLog $lateGuest
    $tooLate = @($server[0]) + $transfers[0..6] + @($lateGap,$transfers[7],$resume)
    Assert-ColdEvidence $transferError @lateMode -HostLog $tooLate -ReaderLog $lateGuest
    foreach ($badGun in 'seed=-11 chamber=13 rounds=3 mounts=1','seed=-12 chamber=19 rounds=3 mounts=1',
        'seed=-12 chamber=13 rounds=2 mounts=1','seed=-12 chamber=13 rounds=3 mounts=0') {
        $wrong = $lateHost -replace 'seed=-12 chamber=13 rounds=3 mounts=1',$badGun
        Assert-ColdEvidence $gearError @lateMode -HostLog $wrong -ReaderLog $lateGuest
    }
    Assert-ColdEvidence $gearError @lateMode -HostLog $lateHost -ReaderLog $lateGuest -WriterLog ($writer -replace 'fired=False','fired=True')
    Assert-ColdEvidence $gearError @lateMode -HostLog $lateHost -ReaderLog $lateGuest -WriterLog ($writer + $writer[2])
    Assert-ColdEvidence $gearError @lateMode -HostLog $lateHost -ReaderLog ($lateGuest -replace 'loose=0','loose=1')
    Assert-ColdEvidence $gearError @lateMode -HostLog $lateHost -ReaderLog ($lateGuest -notmatch 'private gear')
    foreach ($retainedLine in $reader[5,7,8]) {
        Assert-ColdEvidence $gearError @lateMode -HostLog $lateHost -ReaderLog ($lateGuest + $retainedLine)
    }
    foreach ($fake in @(
        ($lateHost -replace 'MetalContainer_Small','FAKE'),
        ($lateHost -replace 'slot=4','slot=3'),
        ($lateHost -replace 'rounds=5','rounds=2')
    )) {
        Assert-ColdEvidence 'Unexpected late transfer' @lateMode -HostLog $fake -ReaderLog $lateGuest
    }

    # Standard startup logs the guest's sent pistol without the accelerated snapshot.
    $sentPistol = '[Disconnect] Sent personal pistol index=1 seed=-12'
    $standardWriter = @($writer[0],$writer[1],$sentPistol,$writer[3])
    Assert-ColdEvidence @lateMode -HostLog $lateHost -WriterLog @($writer[0],$writer[1],$writer[2],$sentPistol,$writer[3]) -ReaderLog $lateGuest
    $standardHost = $lateHost -replace 'chamber=13','chamber=3029506943'
    $standardGuest = @($lateGuest -cne $short)
    Assert-ColdEvidence -Late -HostLog $standardHost -WriterLog $standardWriter -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError -Late -HostLog $standardHost -WriterLog ($standardWriter + $writer[2]) -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError -Late -HostLog $lateHost -WriterLog $standardWriter -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError -Late -HostLog $standardHost -WriterLog ($standardWriter -replace 'seed=-12','seed=-13') -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError -Late -HostLog $standardHost -WriterLog ($standardWriter -replace 'index=1','index=2') -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError -Late -HostLog $standardHost -WriterLog ($standardWriter + $sentPistol) -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError -Late -HostLog $standardHost -WriterLog ($standardWriter -cne $sentPistol) -ReaderLog $standardGuest
    Assert-ColdEvidence $gearError @lateMode -HostLog $standardHost -WriterLog $standardWriter -ReaderLog $lateGuest

    # Only the interrupted host loses the native shutdown footer. The reader
    # still proves its private loadout, but neither peer completes the transfer.
    $commit = '[Tube] PASS committed before acknowledgement id=37 seed=123'
    $pending = '[Tube] PASS interrupted before acknowledgement id=37'
    $hostBase = @($server -cne $resume)
    $readerBase = @($short) + @($reader -cne $resume)
    $cutHost = $hostBase + $commit
    $cutReader = $readerBase + $pending
    $cut = @{ Interrupted=$true; ShortSlides=$true; SkipCoverage=0 }
    $bad = 'Missing or mismatched interruption evidence'
    Assert-ColdEvidence @cut -HostLog $cutHost -ReaderLog $cutReader
    Assert-ColdEvidence 'Invalid late return' @cut -Late -HostLog ($cutHost -replace 'gapMs=29999','gapMs=30000') -ReaderLog $cutReader
    Assert-ColdEvidence 'Out-of-order interruption evidence' @cut -HostLog @($hostBase[0],$commit,$hostBase[1]) -ReaderLog $cutReader
    $premature = @($readerBase -notmatch 'PASS preserved guest damage') + $pending + $readerBase[-1]
    Assert-ColdEvidence 'Out-of-order interruption evidence' @cut -HostLog $cutHost -ReaderLog $premature
    Assert-ColdEvidence $bad @cut -HostLog $hostBase -ReaderLog $cutReader
    Assert-ColdEvidence $bad @cut -HostLog $cutHost -ReaderLog $readerBase
    Assert-ColdEvidence $bad @cut -HostLog ($cutHost + $commit) -ReaderLog $cutReader
    Assert-ColdEvidence $bad @cut -HostLog $cutHost -ReaderLog ($cutReader + $pending)
    Assert-ColdEvidence $bad @cut -HostLog ($hostBase + $pending) -ReaderLog ($readerBase + $commit)
    Assert-ColdEvidence $bad @cut -HostLog $cutHost -ReaderLog $cutReader -WriterLog ($writer + $pending)
    Assert-ColdEvidence $bad @cut -HostLog $cutHost -ReaderLog ($cutReader -replace 'id=37','id=38')
    Assert-ColdEvidence $bad @cut -HostLog ($cutHost -replace 'seed=123','seed=0') -ReaderLog $cutReader
    Assert-ColdEvidence $bad -Interrupted -SkipCoverage 0 -HostLog $cutHost -ReaderLog ($cutReader -cne $short)
    Assert-ColdEvidence 'Unclean cold return' -Interrupted -ShortSlides -HostLog $cutHost -ReaderLog $cutReader
    Assert-ColdEvidence 'Unclean cold return' @cut -HostLog $cutHost -ReaderLog $cutReader -Crash
    Assert-ColdEvidence 'Incomplete ticket' @cut -HostLog ($cutHost + $resume) -ReaderLog $cutReader
    Assert-ColdEvidence 'Incomplete ticket' @cut -HostLog $cutHost -ReaderLog ($cutReader + $resume)
    Assert-ColdEvidence 'Cold restart changed' @cut -HostLog $cutHost -ReaderLog ($cutReader -replace 'mountSeed=17','mountSeed=18')
    Assert-ColdEvidence 'Unexpected interruption evidence' -HostLog ($server + $commit)
    Assert-ColdEvidence 'Unexpected interruption evidence' -ReaderLog ($reader + $pending)
    Write-Host 'PASS synthetic cold return evidence and grace boundaries'
} finally {
    foreach ($path in $paths) {
        foreach ($file in $path,"$path.summary.txt") {
            if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
        }
    }
    Remove-Item -LiteralPath $fixture.FullName
}
