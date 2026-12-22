# Synthetic log replay only. Never consult the game or any saved profile.
$ErrorActionPreference = 'Stop'
$build = Join-Path (Split-Path -Parent $PSScriptRoot) 'build'
$fixture = New-Item -ItemType Directory -Path (Join-Path $build "cold-proof-$([guid]::NewGuid())")
$paths = foreach ($name in 'host','writer','reader') { Join-Path $fixture.FullName "$name.log" }
$original = [guid]::NewGuid()
$fresh = [guid]::NewGuid()
$info = '[Info   :RETUBED Co-op] [Rejoin]'
$profileLine = '[Recomp] user data folder (-recomp-userdata): C:\Synthetic'
$pistol = 'token=1 content=11 seed=-12 chamber=13 fired=False magazine=14 magSeed=-15 rounds=3 live=3 mount=16 mountSeed=17'
$resume = "$info PASS live facility tracking resumed."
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
        [string[]]$ReaderLog=$reader, [switch]$ShortSlides, [switch]$Overlap, [switch]$Crash, [switch]$ExpiredHost)
    $samples = $HostLog,$WriterLog,$ReaderLog
    for ($i=0; $i -lt 3; $i++) {
        $path = $paths[$i]
        Set-Content -LiteralPath $path -Value ($samples[$i] + '[PortTest] gap coverage final: 0 sites, 0 hits')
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
    try { & "$PSScriptRoot/ColdReturnProof.ps1" -Logs $logs -ShortSlides:$ShortSlides 6>$null }
    catch {
        if (!$Reject -or !$_.Exception.Message.StartsWith($Reject)) { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid evidence. Expected '$Reject'." }
}

try {
    Assert-ColdEvidence
    Assert-ColdEvidence -HostLog ($server -replace '29999','3000')
    Assert-ColdEvidence 'Cold return outside grace' -HostLog ($server -replace '29999','30000')
    Assert-ColdEvidence 'Cold return outside grace' -HostLog ($server -replace '29999','2999')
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
    Write-Host 'PASS synthetic cold return evidence and grace boundaries'
} finally {
    foreach ($path in $paths) {
        foreach ($file in $path,"$path.summary.txt") {
            if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
        }
    }
    Remove-Item -LiteralPath $fixture.FullName
}
