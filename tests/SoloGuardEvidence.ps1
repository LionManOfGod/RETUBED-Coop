# No game, real saves or lab profiles. Only the temporary fixture below is guarded.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SoloGuard.ps1"

function Assert-SoloFailure([string]$Expected, [scriptblock]$Exercise) {
    try { $null = & $Exercise }
    catch {
        if ($_.Exception.Message -cne $Expected) { throw }
        return
    }
    throw "Expected the guard to report '$Expected'"
}

# Run GuestRestart against disposable scripts and logs. No game or user files.
function Test-GuestRestartGuard([string]$Mode) {
    $fake = [IO.Directory]::CreateDirectory("$($fixture.FullName)/guest-$Mode").FullName
    $checkout = "$fake/ModDev/Coop"
    $tests = [IO.Directory]::CreateDirectory("$checkout/tests").FullName
    $scripts = [IO.Directory]::CreateDirectory("$checkout/scripts").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/GuestRestart.ps1","$PSScriptRoot/SoloGuard.ps1" -Destination $tests
    $calls = [Collections.Generic.List[string]]::new()
    $savePath = "$fake/install/recompdata/userdata/SaveData"
    $null = [IO.Directory]::CreateDirectory($savePath)
    $wallet = "$savePath/fixture.bin"
    [IO.File]::WriteAllText($wallet,'before')
    Set-Content -LiteralPath "$scripts/Start-Hub.ps1" -Value {
        param([switch]$Pair,[switch]$Campaign,[guid]$Session,[string]$HostAddress)
        if (!$Pair -or !$Campaign -or $Session -eq [guid]::Empty) { throw 'Invalid restart launch.' }
        if ($HostAddress) {
            $calls.Add('offline')
            if ($Mode -eq 'offline') { [IO.File]::WriteAllText($wallet,'after') }
            return
        }
        $calls.Add('pair')
        if ($Mode -eq 'error') { throw 'Synthetic guest launch failed.' }
        if ($Mode -in 'tamper','partialTamper') { [IO.File]::WriteAllText($wallet,'after') }
        $lab = "$checkout/build/lab"
        $null = [IO.Directory]::CreateDirectory("$lab/PairGuest/profiles/$Session/coop")
        $null = [IO.Directory]::CreateDirectory("$lab/PairGuest/logs")
        $null = [IO.Directory]::CreateDirectory("$lab/PairHost/logs")
        # Keep synthetic file timestamps after the captured start on coarse clocks.
        Start-Sleep -Milliseconds 35
        $layout = '[Campaign] Generated seed=123 layout=abc'
        [IO.File]::WriteAllLines("$lab/PairHost/logs/player_host.log",[string[]]@(
            'Reconnected to standing avatar.','PASS parked guest excluded from threat memory.',
            'PASS only a fresh sighting targets the reconnected guest.',$layout))
        foreach ($guest in 1,2) {
            [IO.File]::WriteAllLines("$lab/PairGuest/logs/player_$guest.log",[string[]]@(
                '[Rejoin] PASS quitting original guest.','[Rejoin] PASS preserved guest damage and retained equipment.',$layout))
        }
    }
    $backup = @{}
    foreach ($key in 'USERPROFILE','RETUBED_ROOT','RECOMPLAUNCHER_DATA') {
        $backup[$key] = [Environment]::GetEnvironmentVariable($key)
    }
    try {
        $env:USERPROFILE = "$fake/user"
        $env:RETUBED_ROOT = "$fake/install"
        $env:RECOMPLAUNCHER_DATA = "$fake/launcher"
        . "$tests/SoloGuard.ps1"
        $paths = @(Get-SoloRoots -InstallRoot $env:RETUBED_ROOT)
        if ($paths.Count -ne 3 -or @($paths | Where-Object { !$_.StartsWith($fake) }).Count) {
            throw 'Guest restart guard escaped synthetic roots.'
        }
        $start = (Get-Date).AddMinutes(-1)
        $restartScript = "$tests/GuestRestart.ps1"
        if ($Mode -in 'tamper','partialTamper','offline') {
            Assert-SoloFailure 'Solo save state changed.' {
                if ($Mode -eq 'partialTamper') {
                    # Only the inner guard sees the install wallet.
                    Invoke-SoloGuard -Roots @($paths[0]) -Action { & $restartScript -KeepEquipment } 6>$null
                } else {
                    & $restartScript -KeepEquipment -OfflineHost:($Mode -eq 'offline') 6>$null
                }
            }
            $expected = if ($Mode -eq 'offline') { 'pair,offline' } else { 'pair' }
            if (($calls -join ',') -ne $expected) { throw 'Wrong guest launch count.' }
        } elseif ($Mode -eq 'error') {
            Assert-SoloFailure 'Synthetic guest launch failed.' { & $restartScript -KeepEquipment }
        } else {
            if ($Mode -eq 'standalone') {
                $result = @(& $restartScript -KeepEquipment 6>&1)
            } else {
                if ($Mode -eq 'partial') { $paths = @($paths[0]) }
                $result = @(Invoke-SoloGuard -Roots $paths -Action { & $restartScript -KeepEquipment } 6>&1)
            }
            $expected = if ($Mode -eq 'standalone') { 1 } else { 2 }
            if (@($result -match '^PASS solo save isolation').Count -ne $expected -or
                @($result -match '^PASS live guest restart').Count -ne 1) { throw "Wrong $Mode guard count." }
            $env:RETUBED_ROOT = "$fake/absent"
            $result = @(& $restartScript -KeepEquipment -OfflineHost -VerifySince $start -VerifyUntil (Get-Date).AddMinutes(1) 6>&1)
            if (($calls -join ',') -ne 'pair' -or ($result -match '^PASS solo save isolation') -or
                @($result -match '^PASS live guest restart').Count -ne 1) { throw 'Replay must skip protection and launches.' }
        }
    } finally {
        foreach ($key in $backup.Keys) {
            if ($null -eq $backup[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$backup[$key]) }
        }
    }
}

$base = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = "solo-proof-$([guid]::NewGuid().ToString('N'))"
$fixture = New-Item -ItemType Directory -Path (Join-Path $base.FullName $name)
try {
    $homeRoot = Join-Path $fixture.FullName 'synthetic user'
    $install = Join-Path $fixture.FullName 'install'
    $launcher = Join-Path $fixture.FullName 'alternate launcher'
    $expectedRoots = @(
        (Join-Path $homeRoot 'AppData/LocalLow/RETUBED/RETUBED')
        (Join-Path $install 'recompdata/userdata')
        (Join-Path $launcher 'userdata')
    ) | ForEach-Object { [IO.Path]::GetFullPath($_) }
    $oldUser = $env:USERPROFILE
    $oldLauncher = $env:RECOMPLAUNCHER_DATA
    try {
        $env:USERPROFILE = $homeRoot
        $env:RECOMPLAUNCHER_DATA = $null
        if (Compare-Object $expectedRoots[0,1] @(Get-SoloRoots -InstallRoot $install)) {
            throw 'Wrong default solo paths.'
        }
        $env:RECOMPLAUNCHER_DATA = Join-Path $install 'RECOMPDATA/./'
        if (Compare-Object $expectedRoots[0,1] @(Get-SoloRoots -InstallRoot $install)) {
            throw 'Equivalent launcher paths were not deduplicated.'
        }
        $env:RECOMPLAUNCHER_DATA = $launcher
        if (Compare-Object $expectedRoots @(Get-SoloRoots -InstallRoot $install)) {
            throw 'Missing redirected launcher save path.'
        }
    } finally {
        $env:USERPROFILE = $oldUser
        $env:RECOMPLAUNCHER_DATA = $oldLauncher
    }

    # Only pass hard-coded fixture paths even if root discovery regresses.
    $output = @(Invoke-SoloGuard -Roots $expectedRoots -Action { 'first'; 'second' } 6>&1)
    if (@($output -match '^PASS solo save isolation').Count -ne 1 -or
        (Compare-Object @('first','second') @($output -notmatch '^PASS solo save isolation') -SyncWindow 0)) {
        throw 'Missing clean status or action output.'
    }
    foreach ($path in $expectedRoots) {
        if (Test-Path -LiteralPath $path) { throw 'Guard created a missing user folder.' }
    }
    $save = Join-Path $expectedRoots[0] 'SaveData'
    $slot = Join-Path $save 'slot 1'
    $record = Join-Path $slot 'items.bin'
    $vault = Join-Path $expectedRoots[1] 'Vault'
    $entry = Join-Path $vault 'nested/wallet.dat'
    $extra = Join-Path $expectedRoots[2] 'SaveData'
    foreach ($path in $slot,(Split-Path -Parent $entry)) { $null = [IO.Directory]::CreateDirectory($path) }
    [IO.File]::WriteAllText($record,'ABCD')
    [IO.File]::WriteAllText($entry,'original')
    Invoke-SoloGuard -Roots $expectedRoots -Action {
        [IO.File]::WriteAllText((Join-Path $expectedRoots[0] 'recomp_settings.json'),'{}')
        [IO.File]::WriteAllText((Join-Path $expectedRoots[1] 'player.log'),'log')
    } 6>$null
    Assert-SoloFailure 'synthetic action failed' {
        Invoke-SoloGuard -Roots $expectedRoots -Action { throw 'synthetic action failed' }
    }
    $changed = 'Solo save state changed.'
    Assert-SoloFailure $changed {
        Invoke-SoloGuard -Roots $expectedRoots -Action {
            $stamp = [IO.File]::GetLastWriteTimeUtc($record)
            [IO.File]::WriteAllText($record,'DCBA')
            [IO.File]::SetLastWriteTimeUtc($record,$stamp)
        }
    }
    Assert-SoloFailure $changed {
        Invoke-SoloGuard -Roots $expectedRoots -Action {
            [IO.File]::SetLastWriteTimeUtc($entry,[IO.File]::GetLastWriteTimeUtc($entry).AddMinutes(-2))
        }
    }
    Assert-SoloFailure $changed {
        Invoke-SoloGuard -Roots $expectedRoots -Action {
            [IO.Directory]::SetLastWriteTimeUtc($slot,[IO.Directory]::GetLastWriteTimeUtc($slot).AddMinutes(-2))
        }
    }
    Assert-SoloFailure $changed {
        Invoke-SoloGuard -Roots $expectedRoots -Action { $null = [IO.Directory]::CreateDirectory($extra) }
    }
    Assert-SoloFailure $changed {
        Invoke-SoloGuard -Roots $expectedRoots -Action { [IO.Directory]::Delete($extra) }
    }
    Assert-SoloFailure $changed {
        Invoke-SoloGuard -Roots $expectedRoots -Action { [IO.File]::Delete($entry) }
    }
    $lock = [IO.File]::Open($record,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None)
    try {
        Assert-SoloFailure 'Cannot safely inspect solo save state.' {
            Invoke-SoloGuard -Roots $expectedRoots -Action { throw 'Action ran without a readable baseline.' }
        }
    } finally { $lock.Dispose() }
    $pending = @{ Stream = $null }
    try {
        Assert-SoloFailure 'Cannot safely inspect solo save state.' {
            Invoke-SoloGuard -Roots $expectedRoots -Action {
                $pending.Stream = [IO.File]::Open($record,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None)
            }
        }
    } finally { if ($pending.Stream) { $pending.Stream.Dispose() } }
    foreach ($mode in 'standalone','nested','partial','tamper','partialTamper','offline','error') { Test-GuestRestartGuard $mode }
    Write-Host 'PASS standalone, nested and offline guest protection and verification-only replay.'
    Write-Host 'PASS synthetic solo root selection, isolation, content changes, timestamps, missing paths and read failures.'
} finally {
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName -ne $base.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic solo test path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
