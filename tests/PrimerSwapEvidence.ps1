# Disposable archived files only. No launcher, account or player data is copied.
[CmdletBinding()]
param([string]$Verifier = "$PSScriptRoot/CheckPrimerSwap.ps1")
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'primer-replay-' + [guid]::NewGuid().ToString('N')
$fixture = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$files = 'player_20261222_021439.log','player_20261222_021451.log'
$pairId = [guid]::NewGuid()
$wrongId = [guid]::NewGuid()
$identity = 'gun=-771 mag=214'
$badShape = 'Invalid original primer order or repeated event.'
$badTransfer = 'Primer order, native drop, removal or same-seed survivor mismatch.'
$badLayout = 'Invalid primer campaign layout.'
$badGuest = 'Invalid Guest primer evidence.'
$badHost = 'Invalid Host primer evidence.'
$accepted = 0
$rejected = 0

function Test-PrimerReplay([string]$Fault,[string]$Expected) {
    foreach ($role in 'Host','Guest') {
        $isGuest = $role -eq 'Guest'
        $root = [IO.Path]::GetFullPath("$fixture/build/lab/Pair$role")
        $logs = [IO.Directory]::CreateDirectory("$root/logs").FullName
        $path = Join-Path $logs $files[[int]$isGuest]
        $summary = @($path,'exceptions: 0 (0 distinct)','no crash')
        $event = @(
            "[Recomp] user data folder (-recomp-userdata): $root\profiles\$pairId"
            '[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=6B28D79E'
            if ($isGuest) {
                "[Primers] original $identity order=LLS"
                '[Disconnect] Sent personal pistol index=1 seed=-771'
                '[Disconnect] PASS drawn tether mode=1 index=25'
                "[Primers] offline $identity order=SLL"
                '[Disconnect] PASS removed guest pistol assembly.'
                "[Primers] PASS retained $identity order=SLL"
            } else {
                '[Disconnect] Restored personal M1911A1 seed=-771 chamber=3029506943 rounds=3 mounts=1'
                "[Primers] PASS dropped $identity order=LLS"
                '[Disconnect] PASS retained avatar and released physical belt item at 30 seconds.'
            }
            '[Info   :RETUBED Co-op] PASS campaign layout agreement and facility tracking'
            '[Info   :RETUBED Co-op] PASS Hub capture with independent desktop peer'
        )
        if ($isGuest) {
            switch ($Fault) {
                'peer' { $event[0] = $event[0].Replace("$pairId","$wrongId") }
                'root' { $event[0] = $event[0].Replace($root,"$fixture/other/PairGuest") }
                'layout' { $event[1] = $event[1].Replace('6B28D79E','6B28D79F') }
                'original' { $event[2] = $event[2].Replace('LLS','LSL') }
                'zero' { $event[2] = $event[2].Replace('214','0') }
                'sent' { $event[3] = $event[3].Replace('-771','77') }
                'wrongHand' { $event[4] = $event[4].Replace('25','24') }
                'offline' { $event[5] = $event[5].Replace('SLL','LLS') }
                'wrongMag' { $event[7] = $event[7].Replace('214','215') }
                'survivor' { $event[7] = $event[7].Replace('SLL','LLS') }
                'lateDraw' { $event[4],$event[5] = $event[5],$event[4] }
                'earlySend' { $event[2],$event[3] = $event[3],$event[2] }
                'extraSend' { $event += $event[3].Replace('-771','-772') }
                'early' { $event[6],$event[7] = $event[7],$event[6] }
                'late' { $event[5],$event[6] = $event[6],$event[5] }
                'reordered' { $event[2],$event[5] = $event[5],$event[2] }
                'exception' { $summary[1] = 'exceptions: 1 (1 distinct)' }
                'error' { $event += '[Error  :RETUBED Co-op] test failure' }
            }
        } else {
            switch ($Fault) {
                'seed' { $event[1] = $event[1].Replace('-2000510018','-2000510017') }
                'rounds' { $event[2] = $event[2].Replace('rounds=3','rounds=2') }
                'empty' { $event[2] = $event[2].Replace('3029506943','0') }
                'wrongGun' { $event[3] = $event[3].Replace('-771','-773') }
                'wrongDropMag' { $event[3] = $event[3].Replace('214','215') }
                'drop' { $event[3] = $event[3].Replace('LLS','SLL') }
                'earlyDrop' { $event[2],$event[3] = $event[3],$event[2] }
                'lateDrop' { $event[3],$event[4] = $event[4],$event[3] }
                'extraDrop' { $event += $event[2].Replace('-771','-772') }
                'summary' { $summary[0] = "$path.stale" }
                'crash' { $summary[2] = 'crash' }
                'cleanup' { $event += "Can't add component to object that is being destroyed." }
                'declined' { $event += '[Disconnect] Declined gear drop. synthetic failure' }
            }
        }
        if ($Fault -cmatch "^(omit|repeat)$role(\d+)$") {
            $i = [int]$Matches[2]
            if ($Matches[1] -ceq 'omit') { $event[$i] = 'omitted' } else { $event += $event[$i] }
        }
        Set-Content -LiteralPath $path -Value $event
        Set-Content -LiteralPath "$path.summary.txt" -Value $summary
    }
    try {
        $output = @(& "$fixture/tests/CheckPrimerSwap.ps1" -ReplayLogs $files 6>&1 | ForEach-Object { "$_" })
    } catch {
        if (!$Expected -or $_.Exception.Message -cne $Expected) { throw }
        $script:rejected++
        return
    }
    if ($Expected) { throw "Primer replay accepted $Fault." }
    if (@($output -ceq "PASS original LLS on host, replacement SLL on guest, $identity profile=$pairId").Count -ne 1) {
        throw 'Missing paired replay success marker.'
    }
    $script:accepted++
}

try {
    $null = [IO.Directory]::CreateDirectory("$fixture/tests")
    Copy-Item -LiteralPath $Verifier -Destination "$fixture/tests/CheckPrimerSwap.ps1"
    "function Get-SoloRoots { throw 'Unexpected live launcher path.' }" |
        Set-Content -LiteralPath "$fixture/tests/SoloGuard.ps1"
    Test-PrimerReplay
    Test-PrimerReplay 'peer' 'Mismatched primer pair.'
    foreach ($fault in 'root','error','exception') { Test-PrimerReplay $fault $badGuest }
    foreach ($fault in 'summary','crash','cleanup','declined') { Test-PrimerReplay $fault $badHost }
    foreach ($fault in 'seed','layout') { Test-PrimerReplay $fault $badLayout }
    foreach ($fault in 'original','zero','reordered') { Test-PrimerReplay $fault $badShape }
    foreach ($fault in 'sent','wrongHand','offline','wrongMag','survivor','early','late',
        'lateDraw','earlySend','extraSend','earlyDrop','lateDrop','extraDrop',
        'rounds','empty','wrongGun','wrongDropMag','drop') { Test-PrimerReplay $fault $badTransfer }
    foreach ($role in 'Host','Guest') {
        $expect = if ($role -eq 'Host') {
            $badHost,$badLayout,$badTransfer,$badShape,$badTransfer,$badHost,$badHost
        } else {
            $badGuest,$badLayout,$badShape,$badTransfer,$badTransfer,$badShape,$badTransfer,$badShape,$badGuest,$badGuest
        }
        for ($i=0; $i -lt $expect.Count; $i++) {
            Test-PrimerReplay "omit$role$i" $expect[$i]
            Test-PrimerReplay "repeat$role$i" $expect[$i]
        }
    }
    Write-Host "PASS primer replay valid=$accepted rejected=$rejected"
} finally {
    $target = Get-Item -LiteralPath $fixture
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
