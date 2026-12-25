# Synthetic TA2 evidence only. Start-Hub owns process time, session and clean exit checks.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'threat-two-' + [guid]::NewGuid().ToString('N')
$root = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName

function Write-TwoCheckpoint {
    param([string]$Json = (@{Data=$data} | ConvertTo-Json -Depth 6 -Compress))
    $stream = [IO.Compression.GZipStream]::new([IO.File]::Create($checkpoint),[IO.Compression.CompressionMode]::Compress)
    $writer = [IO.StreamWriter]::new($stream)
    try { $writer.Write($Json) } finally { $writer.Dispose() }
}

function Test-TwoArchive {
    param([string[]]$Server=$hostLines,[string[]]$Client=$guestLines,[guid]$Profile=$session,[string]$Reject,[switch]$Reopen,
        [string[]]$HostNpc=@($hostVisible),[string[]]$GuestNpc=@($guestVisible))
    [IO.File]::WriteAllLines($hostLog,($HostNpc + $Server))
    [IO.File]::WriteAllLines($guestLog,($GuestNpc + $Client))
    try { $output = @(& "$tests/VerifyTwo.ps1" -Profile $Profile -HostLog $hostLog -GuestLog $guestLog -Reopen:$Reopen 6>&1) }
    catch {
        if (!$Reject -or !$_.Exception.Message.StartsWith("Invalid TA2 $Reject",[StringComparison]::Ordinal)) { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid TA2 evidence for $Reject." }
    $expected = if ($Reopen) { 'PASS TA2 restored both completed without another handoff.' }
                else { 'PASS TA2 pistol=17 shotgun=28 retained spare=39 and both objectives complete.' }
    if (@([string[]]$output -ceq $expected).Count -ne 1) {
        throw 'Missing TA2 identity and completion proof.'
    }
}

function Test-TwoCheckpoint([string]$Reject) {
    Test-TwoArchive -Reject $Reject
    Test-TwoArchive @reopenCase -Reject $Reject
}

try {
    $tests = [IO.Directory]::CreateDirectory("$root/tests").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/VerifyTwo.ps1" -Destination $tests
    Copy-Item -LiteralPath "$PSScriptRoot/VerifyHubNpc.ps1" -Destination $tests
    $session = [guid]::NewGuid()
    $lab = "$root/build/lab"
    $slot = [IO.Directory]::CreateDirectory("$lab/PairHost/profiles/$session/coop/slot-1").FullName
    $checkpoint = "$slot/WorkOrders.json.gz"
    $hostLog = Join-Path ([IO.Directory]::CreateDirectory("$lab/PairHost/logs").FullName) 'player_20261221_120000.log'
    $guestLog = Join-Path ([IO.Directory]::CreateDirectory("$lab/PairGuest/logs").FullName) 'player_20261221_120012.log'
    $end = '[Info   :Multiplayer by LionManOfGod] [Delivery] PASS threat Hub complete'
    $hostLines = @(
        '[Delivery] PASS TA2 partial pistol=17 held shotgun=28 progress=1/0 unpaid'
        '[Delivery] PASS TA2 repeat negative spare=39 held shotgun=28'
        '[Delivery] PASS TA2 paid pistol=17 shotgun=28 spare=39 xp=100 each'
        $end
    )
    $guestLines = @(
        '[Delivery] PASS TA2 retired pistol=17 held shotgun=28'
        '[Delivery] PASS TA2 retired shotgun=28 kept spare=39'
        $end
    )
    $restored = '[Delivery] PASS TA2 restored both completed'
    $reopenCase = @{Server=@($restored,$end); Client=@($end); Reopen=$true}
    $order = 'extref://footlong.base/wo_threatassessment2'
    $first = $order + '_0'
    $second = $order + '_1'
    $hostVisible = '[HubNPC] PASS host visible with rescue flag 2'
    $guestVisible = '[HubNPC] PASS guest visible with local rescue locked'
    $flag = 'extref://footlong.base/FacilityFlag/CannedMeat'
    $data = @{
        CoopFlags = @{$flag=2}
        CompletedWorkOrdersRefs = @($order)
        CompletedObjectives = @($first,$second)
        ObjectiveProgress = @{$first=1; $second=1}
        ObjectiveProgressTarget = @{$first=1; $second=1}
    }
    Write-TwoCheckpoint
    Test-TwoCheckpoint
    Test-TwoArchive -GuestNpc @() -Reject 'visibility'
    Test-TwoArchive @reopenCase -HostNpc @() -Reject 'visibility'
    Test-TwoArchive -HostNpc @($guestVisible) -Reject 'visibility'
    Test-TwoArchive @reopenCase -GuestNpc @($guestVisible,$guestVisible) -Reject 'visibility'
    Test-TwoArchive -GuestNpc @() -Client ($guestLines + $guestVisible) -Reject 'visibility'
    $data.CoopFlags = @{$flag.ToLowerInvariant()=2}
    Write-TwoCheckpoint
    Test-TwoCheckpoint 'rescue'
    $data.CoopFlags = @{}
    foreach ($wrong in 1,'2',3) {
        $data.CoopFlags[$flag] = $wrong
        Write-TwoCheckpoint
        Test-TwoCheckpoint 'rescue'
    }
    $data.CoopFlags[$flag] = 2
    Write-TwoCheckpoint
    Test-TwoArchive -Server $reopenCase.Server -Client $reopenCase.Client -Reject 'marker count'
    Test-TwoArchive -Reopen -Reject 'restored delivery evidence'
    Test-TwoArchive -Reopen -Server @($end) -Client @($end) -Reject 'restored delivery evidence'
    Test-TwoArchive -Reopen -Server @($end,$restored) -Client @($end) -Reject 'restored delivery evidence'
    Test-TwoArchive -Reopen -Server @($restored,$restored,$end) -Client @($end) -Reject 'restored delivery evidence'
    Test-TwoArchive -Reopen -Server @($restored,$end) -Client @($restored,$end) -Reject 'restored delivery evidence'
    Test-TwoArchive -Reopen -Server @($restored,$end) -Client @($end,$end) -Reject 'restored delivery evidence'
    Test-TwoArchive -Reopen -Server @($hostLines[2],$end) -Client @($end) -Reject 'restored delivery evidence'
    foreach ($stale in $hostLines[0..2] + $guestLines[0..1]) {
        Test-TwoArchive -Reopen -Server @($stale,$restored,$end) -Client @($end) -Reject 'restored delivery evidence'
        Test-TwoArchive -Reopen -Server @($restored,$end) -Client @($stale,$end) -Reject 'restored delivery evidence'
    }
    # A historical running entry alone does not contradict the completed native order.
    $data.RunningWorkOrdersRefs = @($order)
    Write-TwoCheckpoint
    Test-TwoCheckpoint
    Test-TwoArchive -Profile ([guid]::Empty) -Reject 'profile'
    Test-TwoArchive -Profile ([guid]::NewGuid()) -Reject 'primary checkpoint'
    foreach ($line in $hostLines) {
        Test-TwoArchive -Server ($hostLines -cne $line) -Reject 'marker count'
        Test-TwoArchive -Server ($hostLines + $line) -Reject 'marker count'
    }
    foreach ($line in $guestLines) {
        Test-TwoArchive -Client ($guestLines -cne $line) -Reject 'marker count'
        Test-TwoArchive -Client ($guestLines + $line) -Reject 'marker count'
    }
    Test-TwoArchive -Server ($hostLines + '[Delivery] PASS restored threat give=1/3 kills=0/3') -Reject 'marker count'
    Test-TwoArchive -Client ($guestLines + '[Delivery] PASS guest retired threat cell id=17') -Reject 'marker count'
    Test-TwoArchive -Server $hostLines[1,0,2,3] -Reject 'delivery order'
    Test-TwoArchive -Client $guestLines[1,0,2] -Reject 'delivery order'
    Test-TwoArchive -Server $hostLines[0,1,3,2] -Reject 'marker count'
    Test-TwoArchive -Server ($hostLines -replace 'progress=1/0','progress=1/1') -Reject 'delivery order'
    Test-TwoArchive -Server ($hostLines -replace 'xp=100','xp=200') -Reject 'payment marker'
    Test-TwoArchive -Client ($guestLines -replace 'pistol=17','pistol=16') -Reject 'delivery order'
    Test-TwoArchive -Client ($guestLines -replace 'held shotgun=28','held shotgun=29') -Reject 'delivery order'
    Test-TwoArchive -Client ($guestLines -replace 'kept spare=39','kept spare=38') -Reject 'delivery order'
    foreach ($pair in @('17','28'),@('17','39'),@('28','39'),@('39','4294967296')) {
        Test-TwoArchive -Server ($hostLines -replace $pair[0],$pair[1]) -Client ($guestLines -replace $pair[0],$pair[1]) -Reject 'cell identity'
    }
    Test-TwoArchive -Server ($hostLines -replace '17','0') -Client ($guestLines -replace '17','0') -Reject 'payment marker'

    # The verifier must require a valid primary even when a good backup exists.
    [IO.File]::Move($checkpoint,"$checkpoint.bak")
    Test-TwoCheckpoint 'primary checkpoint'
    [IO.File]::WriteAllBytes($checkpoint,[byte[]](255,255,255,255))
    Test-TwoCheckpoint 'primary checkpoint'
    Write-TwoCheckpoint -Json '{"Data":'
    Test-TwoCheckpoint 'primary checkpoint'
    foreach ($field in 'CompletedWorkOrdersRefs','CompletedObjectives') {
        $valid = $data[$field]
        foreach ($ref in $valid) {
            $data[$field] = @($valid -cne $ref)
            Write-TwoCheckpoint
            Test-TwoCheckpoint "completion in $field"
            $data[$field] = $valid + $ref.ToUpperInvariant()
            Write-TwoCheckpoint
            Test-TwoCheckpoint "completion in $field"
        }
        $data[$field] = $valid + @(1)
        Write-TwoCheckpoint
        Test-TwoCheckpoint "completion in $field"
        $data[$field] = $valid
    }
    foreach ($field in 'ObjectiveProgress','ObjectiveProgressTarget') {
        foreach ($key in $first,$second) {
            $data[$field].Remove($key)
            Write-TwoCheckpoint
            Test-TwoCheckpoint $field
            foreach ($bad in 0,2,'1',$true) {
                $data[$field][$key] = $bad
                Write-TwoCheckpoint
                Test-TwoCheckpoint $field
            }
            $data[$field][$key] = 1
        }
    }
    Write-TwoCheckpoint
    Test-TwoCheckpoint
    Write-Host 'PASS synthetic TA2 cell identities, delivery order, payment, stale evidence, primary checkpoint and reopen.'
} finally {
    $target = Get-Item -LiteralPath $root
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic TA2 path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
