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
    Write-Host 'PASS synthetic solo root selection, isolation, content changes, timestamps, missing paths and read failures.'
} finally {
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName -ne $base.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic solo test path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
