# Exercise both real account readers against a disposable synthetic pair and restore.
$ErrorActionPreference = 'Stop'
$build = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'ta2-accounts-' + [guid]::NewGuid().ToString('N')
$root = (New-Item -ItemType Directory -Path (Join-Path $build.FullName $name)).FullName
$original = [guid]::NewGuid()
$copy = [guid]::NewGuid()
$scope = [guid]::NewGuid()
$owners = @{host=[guid]::NewGuid(); guests=[guid]::NewGuid()}
$ledgers = @{host=[guid]::NewGuid(); guests=[guid]::NewGuid()}
$order = 'extref://footlong.base/wo_threatassessment2'
$tutorial = 'extref://footlong.base/wo_001_confirmdigitcount'
$other = 'extref://footlong.base/wo_threatassessment1'

function Write-TwoAccount {
    param([string]$Role,[string[]]$Receipts,[int]$XP,[int]$Cash=0,[int]$Metal=0,
        [guid]$Ledger=$ledgers[$Role],[guid]$Profile=$copy)
    $owner = $owners[$Role]
    $path = "$lab/PairHost/profiles/$Profile/coop/slot-1/$Role/$($owner.ToString('N')).account"
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($path))
    try {
        $writer.Write(0x32434352) # RCC2
        $writer.Write($owner.ToByteArray())
        $writer.Write($Cash)
        $writer.Write(0) # Empty stash after the Hub redraw.
        $writer.Write(0x3152574F) # OWR1
        $writer.Write($Ledger.ToByteArray())
        foreach ($value in 0,$Metal,0,$XP,$Receipts.Count) { $writer.Write([int]$value) }
        foreach ($key in $Receipts) {
            $bytes = [Text.Encoding]::UTF8.GetBytes($key)
            $writer.Write($bytes.Length)
            $writer.Write($bytes)
        }
    } finally { $writer.Dispose() }
}

function Test-TwoAccounts([string]$Reject,[switch]$Compare) {
    $argsForCheck = @{Profile=$copy}
    if ($Compare) { $argsForCheck.BeforeProfile = $original }
    try { & "$tests/VerifyTwoAccounts.ps1" @argsForCheck 6>$null }
    catch {
        if (!$Reject -or $_.Exception.Message -cne $Reject) { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid TA2 evidence. Expected '$Reject'." }
}

try {
    $tests = [IO.Directory]::CreateDirectory("$root/tests").FullName
    foreach ($script in 'VerifyTwoAccounts.ps1','VerifyRestartAccounts.ps1') {
        Copy-Item -LiteralPath "$PSScriptRoot/$script" -Destination $tests
    }
    $lab = "$root/build/lab"
    foreach ($id in $original,$copy) {
        $authority = "$lab/PairHost/profiles/$id/coop"
        $visitor = "$lab/PairGuest/profiles/$id/coop"
        $slot = "$authority/slot-1"
        foreach ($folder in "$slot/host","$slot/guests",$visitor) {
            [void][IO.Directory]::CreateDirectory($folder)
        }
        [IO.File]::WriteAllBytes("$authority/player.id",$owners.host.ToByteArray())
        [IO.File]::WriteAllBytes("$visitor/player.id",$owners.guests.ToByteArray())
        [IO.File]::WriteAllBytes("$slot/campaign.id",$scope.ToByteArray())
        Write-TwoAccount host @($tutorial,$order) 125 -Profile $id
        Write-TwoAccount guests @($order) 100 -Profile $id
    }
    Test-TwoAccounts
    Test-TwoAccounts -Compare
    $changed = 'Offline check failed during unchanged accounts and campaign scope.'
    $badGuest = 'Invalid TA2 payment evidence for guests.'
    Write-TwoAccount guests @($order,$tutorial) 125
    Test-TwoAccounts
    Test-TwoAccounts $changed -Compare
    Write-TwoAccount guests @($order,$tutorial) 100
    Test-TwoAccounts $badGuest
    Write-TwoAccount guests @($order,$other) 125
    Test-TwoAccounts $badGuest
    Write-TwoAccount guests @($order,$order) 200
    Test-TwoAccounts 'Offline check failed during current account validation.'
    Write-TwoAccount guests @($other) 100
    Test-TwoAccounts $badGuest
    foreach ($xp in 0,99,125,200) {
        Write-TwoAccount guests @($order) $xp
        Test-TwoAccounts $badGuest
    }
    Write-TwoAccount guests @($order) 100 -Cash 1
    Test-TwoAccounts $badGuest
    Write-TwoAccount guests @($order) 100 -Metal 1
    Test-TwoAccounts $badGuest
    Write-TwoAccount guests @($order) 100
    Write-TwoAccount host @($tutorial) 25
    Test-TwoAccounts 'Invalid TA2 payment evidence for host.'
    Write-TwoAccount host @($tutorial,$order) 125 -Ledger ([guid]::NewGuid())
    Test-TwoAccounts
    Test-TwoAccounts $changed -Compare
    Write-TwoAccount host @($tutorial,$order) 125
    [IO.File]::WriteAllBytes("$slot/campaign.id",[guid]::NewGuid().ToByteArray())
    Test-TwoAccounts $changed -Compare
    [IO.File]::WriteAllBytes("$slot/campaign.id",$scope.ToByteArray())
    foreach ($journal in "$slot/work-order.pending","$lab/PairHost/profiles/$original/coop/slot-1/host/work-order-$($scope.ToString('N')).pending.new") {
        [IO.File]::WriteAllText($journal,'pending')
        Test-TwoAccounts 'Invalid TA2 payment evidence. A reward journal remains.' -Compare
        [IO.File]::Delete($journal)
    }
    Test-TwoAccounts -Compare
    Write-Host 'PASS synthetic TA2 receipts, XP, replay prevention and identical restored accounts.'
} finally {
    $target = Get-Item -LiteralPath $root
    if ($target.Parent.FullName -ne $build.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic TA2 path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
