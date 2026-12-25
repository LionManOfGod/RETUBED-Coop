# Exercise the verifier and wrapper with synthetic files and no game processes.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'threat-evidence-' + [guid]::NewGuid().ToString('N')
$root = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName

function Test-ThreatCase {
    param([string[]]$Server=$writer,[string[]]$Client=$guest,[switch]$Reopen,[string]$Reject,
        [string[]]$HostNpc=@($hostVisible),[string[]]$GuestNpc=@($guestVisible))
    [IO.File]::WriteAllLines($hostLog,($HostNpc + $Server))
    [IO.File]::WriteAllLines($guestLog,($GuestNpc + $Client))
    $stream = [IO.Compression.GZipStream]::new([IO.File]::Create("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Compress)
    $json = [IO.StreamWriter]::new($stream)
    try { $json.Write((@{Data=$data} | ConvertTo-Json -Depth 6 -Compress)) }
    finally { $json.Dispose() }
    try {
        $null = & "$tests/VerifyThreat.ps1" -Profile $session -HostLog $hostLog -GuestLog $guestLog -Reopen:$Reopen 6>$null
    } catch {
        if (!$Reject -or $_.Exception.Message -cnotmatch '^Invalid threat ') { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid threat evidence for $Reject." }
}

function Test-ThreatWrapper {
    param([switch]$TestSecond)
    $fakeProject = "$root/ModDev/Coop"
    $fakeTests = [IO.Directory]::CreateDirectory("$fakeProject/tests").FullName
    $fakeScripts = [IO.Directory]::CreateDirectory("$fakeProject/scripts").FullName
    $dummy = Join-Path ([IO.Directory]::CreateDirectory("$fakeProject/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](1,2,3))
    Copy-Item -LiteralPath "$PSScriptRoot/CheckThreat.ps1" -Destination $fakeTests
    Set-Content -LiteralPath "$fakeTests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $root) { throw 'Wrong synthetic install.' }
    'synthetic'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'synthetic') { throw 'Wrong guard scope.' }
    $steps.Add('guard')
    try { & $Action } finally { $steps.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeScripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[guid]$Session)
if (!$Pair -or !$Campaign -or !$Session -or $Session -eq [guid]::Empty -or
    $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or
    $env:RETUBED_COOP_TRADE_INTERRUPT -or $env:RETUBED_COOP_PURCHASE_LAB -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne 2) { throw 'Invalid synthetic trial settings.' }
if ($env:RETUBED_COOP_TRIAL_GIVE -ceq $fixturePair.Mode) {
    $steps.Add('write')
    if (!$seen.Add($Session)) { throw 'Reused writer profile.' }
    $fixturePair.Writer = $Session
} elseif ($env:RETUBED_COOP_TRIAL_GIVE -ceq ($fixturePair.Mode + '-read')) {
    $steps.Add('read')
    if ($Session -ne $fixturePair.Copy -or $Session -eq $fixturePair.Writer) { throw 'Wrong restored profile.' }
    if ($fault -eq 'reader') { throw 'Synthetic reader failed.' }
} else { throw 'Wrong synthetic trial mode.' }
'@
    Set-Content -LiteralPath "$fakeTests/VerifyTwoAccounts.ps1" -Value @'
[CmdletBinding()]
param([guid]$Profile,[guid]$BeforeProfile)
if ($fixturePair.Mode -cne 'threat2') { throw 'Unexpected TA2 account verification.' }
if ($PSBoundParameters.ContainsKey('BeforeProfile')) {
    if (!$fixturePair.Copy -or $Profile -ne $fixturePair.Copy -or $BeforeProfile -ne $fixturePair.Writer) {
        throw 'Wrong restored account comparison.'
    }
    $steps.Add('compare')
    if ($fault -eq 'comparison') { throw 'Synthetic account comparison failed.' }
} else {
    if (!$fixturePair.Writer -or $Profile -ne $fixturePair.Writer) { throw 'Wrong original account profile.' }
    $steps.Add('verify')
    if ($fault -eq 'accounts') { throw 'Synthetic writer account check failed.' }
}
'@
    Set-Content -LiteralPath "$fakeTests/RestorePair.ps1" -Value @'
[CmdletBinding()]
param([guid]$SourceProfile,[guid]$NewProfile)
$steps.Add('restore')
if ($SourceProfile -ne $fixturePair.Writer -or !$NewProfile -or $NewProfile -eq [guid]::Empty -or
    $NewProfile -eq $SourceProfile) { throw 'Wrong wrapper restore arguments.' }
# Simulate a missing source or a destination already present in the lab.
if ($fault -eq 'source') { [void]$seen.Remove($fixturePair.Writer) }
if ($fault -eq 'reuse') { [void]$seen.Add($NewProfile) }
if (!$seen.Contains($SourceProfile)) { throw 'Wrong restore source.' }
if (!$seen.Add($NewProfile)) { throw 'Reused restore destination.' }
$fixturePair.Copy = $NewProfile
'@
    $inherited = @{
        RETUBED_ROOT = $root
        RETUBED_COOP_TRIAL_GIVE = 'reward'
        RETUBED_COOP_TRIAL_SEED = '42'
        RETUBED_COOP_TRIAL_REJOIN = 'write'
        RETUBED_COOP_TRADE_INTERRUPT = 'stale'
        RETUBED_COOP_PURCHASE_LAB = 'stale'
    }
    $saved = @{}
    $seen = [Collections.Generic.HashSet[guid]]::new()
    try {
        foreach ($key in $inherited.Keys) {
            $saved[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key,$inherited[$key])
        }
        $faults = @('none','source','reuse','reader')
        $options = @{}
        $trialMode = 'threat'
        if ($TestSecond) {
            $faults += 'accounts','comparison'
            $options.Second = $true
            $trialMode = 'threat2'
        }
        foreach ($fault in $faults) {
            if ($fault -eq 'reuse') {
                foreach ($key in 'RETUBED_COOP_TRIAL_GIVE','RETUBED_COOP_TRIAL_SEED') {
                    $inherited[$key] = $null
                    [Environment]::SetEnvironmentVariable($key,[NullString]::Value)
                }
            }
            $fixturePair = @{Mode=$trialMode}
            $steps = [Collections.Generic.List[string]]::new()
            $expected = switch ($fault) {
                'source' { 'Wrong restore source.' }
                'reuse' { 'Reused restore destination.' }
                'reader' { 'Synthetic reader failed.' }
                'accounts' { 'Synthetic writer account check failed.' }
                'comparison' { 'Synthetic account comparison failed.' }
            }
            $errorText = $null
            try { & "$fakeTests/CheckThreat.ps1" @options 6>$null }
            catch { $errorText = $_.Exception.Message }
            if ($errorText -cne $expected) { throw "Unexpected wrapper result for $fault ($errorText)." }
            $order = 'guard write'
            if ($TestSecond) { $order += ' verify' }
            if ($fault -ne 'accounts') { $order += ' restore' }
            if ($fault -in 'none','reader','comparison') { $order += ' read' }
            if ($TestSecond -and $fault -in 'none','comparison') { $order += ' compare' }
            if (($steps -join ' ') -cne "$order finally") { throw "Wrong wrapper order for $trialMode $fault ($steps)." }
            foreach ($key in $inherited.Keys) {
                if ([Environment]::GetEnvironmentVariable($key) -cne $inherited[$key]) {
                    throw "Wrapper leaked $key after $fault."
                }
            }
            [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
        }
    } finally {
        foreach ($key in $saved.Keys) {
            if ($null -eq $saved[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
            else { [Environment]::SetEnvironmentVariable($key,$saved[$key]) }
        }
    }
}

try {
    $tests = [IO.Directory]::CreateDirectory("$root/tests").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/VerifyThreat.ps1" -Destination $tests
    Copy-Item -LiteralPath "$PSScriptRoot/VerifyHubNpc.ps1" -Destination $tests
    $session = [guid]::NewGuid()
    $lab = "$root/build/lab"
    $slot = [IO.Directory]::CreateDirectory("$lab/PairHost/profiles/$session/coop/slot-1").FullName
    $hostLog = Join-Path ([IO.Directory]::CreateDirectory("$lab/PairHost/logs").FullName) 'player_20261221_120000.log'
    $guestLog = Join-Path ([IO.Directory]::CreateDirectory("$lab/PairGuest/logs").FullName) 'player_20261221_120012.log'
    $order = 'extref://footlong.base/wo_threatassessment1'
    $kill = $order + '_0'
    $give = $order + '_1'
    $hostVisible = '[HubNPC] PASS host visible with rescue flag 2'
    $guestVisible = '[HubNPC] PASS guest visible with local rescue locked'
    $flag = 'extref://footlong.base/FacilityFlag/CannedMeat'
    $data = @{
        CoopFlags = @{$flag=2}
        UnlockedWorkOrdersRefs = @($order)
        RunningWorkOrdersRefs = @($order)
        CompletedWorkOrdersRefs = @()
        CompletedObjectives = @()
        ObjectiveProgress = @{$kill=0; $give=1}
        ObjectiveProgressTarget = @{$kill=3; $give=3}
    }
    $control = '[Delivery] PASS threat container ineligible id=37'
    $tucked = '[Delivery] PASS threat tucked priority negative id=37'
    $credit = '[Delivery] PASS threat guest give=1/3 kills=0/3 unpaid id=37'
    $retired = '[Delivery] PASS guest retired threat cell id=37'
    $restored = '[Delivery] PASS restored threat give=1/3 kills=0/3'
    $done = '[Info   :Multiplayer by LionManOfGod] [Delivery] PASS threat Hub complete'
    $writer = @($control,$tucked,$credit,$done)
    $guest = @($retired,$done)
    $reader = @($restored,$done)
    $reopen = @{Server=$reader; Client=@($done); Reopen=$true}
    Test-ThreatCase
    Test-ThreatCase @reopen
    Test-ThreatCase -HostNpc @() -Reject 'host visibility missing'
    Test-ThreatCase @reopen -GuestNpc @() -Reject 'guest visibility missing'
    Test-ThreatCase -GuestNpc @($hostVisible) -Reject 'guest rescue overwritten'
    Test-ThreatCase @reopen -HostNpc @($hostVisible,$hostVisible) -Reject 'repeated visibility'
    Test-ThreatCase -HostNpc @() -Server ($writer + $hostVisible) -Reject 'visibility after handoff'
    $data.Remove('CoopFlags')
    Test-ThreatCase -Reject 'missing flags'
    $data.CoopFlags = @{}
    Test-ThreatCase @reopen -Reject 'default rescue flag'
    foreach ($wrong in 0,1,3,'2',2.5) {
        $data.CoopFlags[$flag] = $wrong
        Test-ThreatCase -Reject 'wrong rescue flag'
        Test-ThreatCase @reopen -Reject 'wrong restored rescue flag'
    }
    $data.CoopFlags[$flag] = 2
    foreach ($mark in $writer) {
        Test-ThreatCase -Server ($writer -cne $mark) -Reject "missing $mark"
        Test-ThreatCase -Server ($writer + $mark) -Reject "duplicate $mark"
    }
    foreach ($mark in $guest) {
        Test-ThreatCase -Client ($guest -cne $mark) -Reject "missing guest $mark"
        Test-ThreatCase -Client ($guest + $mark) -Reject "duplicate guest $mark"
    }
    Test-ThreatCase -Server $writer[1,0,2,3] -Reject 'late negative control'
    Test-ThreatCase -Server $writer[0,2,1,3] -Reject 'credit before tucked probe'
    Test-ThreatCase -Server $writer[0,1,3,2] -Reject 'early host completion'
    Test-ThreatCase -Client $guest[1,0] -Reject 'early guest completion'
    Test-ThreatCase -Client ($guest -replace 'id=37','id=38') -Reject 'different retired cell'
    Test-ThreatCase -Server @($control,$tucked.Replace('37','38'),$credit,$done) -Reject 'different tucked cell'
    Test-ThreatCase -Server ($writer -replace 'id=37','id=0') -Client ($guest -replace 'id=37','id=0') -Reject 'zero ID'
    Test-ThreatCase -Server ($writer -replace 'unpaid','paid') -Reject 'unexpected payout'
    Test-ThreatCase -Server ($writer -replace 'give=1','give=2') -Reject 'extra Give'
    Test-ThreatCase -Server ($writer -replace 'kills=0','kills=1') -Reject 'extra kill'
    Test-ThreatCase -Server ($writer + $retired) -Reject 'host retired cell'
    Test-ThreatCase -Client ($guest + $credit) -Reject 'guest credited cell'
    Test-ThreatCase -Reopen -Reject 'writer as reopen'
    Test-ThreatCase -Server $reader -Client @($done) -Reject 'reopen as writer'
    Test-ThreatCase -Reopen -Server @($done) -Client @($done) -Reject 'missing restore'
    Test-ThreatCase -Reopen -Server ($reader + $restored) -Client @($done) -Reject 'duplicate restore'
    Test-ThreatCase -Reopen -Server $reader -Client $guest -Reject 'replayed retirement'
    Test-ThreatCase -Reopen -Server @($credit,$restored,$done) -Client @($done) -Reject 'replayed credit'
    Test-ThreatCase -Reopen -Server ($reader -replace 'give=1','give=0') -Client @($done) -Reject 'reset live progress'
    Test-ThreatCase -Server ($writer -replace 'id=37','id=4294967296') -Client ($guest -replace 'id=37','id=4294967296') -Reject 'cell overflow'
    foreach ($field in 'RunningWorkOrdersRefs','UnlockedWorkOrdersRefs','CompletedWorkOrdersRefs') {
        $valid = $data[$field]
        $data.Remove($field)
        Test-ThreatCase -Reject "missing $field"
        $data[$field] = $order
        Test-ThreatCase -Reject "scalar $field"
        $data[$field] = $valid + @($order)
        Test-ThreatCase @reopen -Reject "extra $field"
        $data[$field] = $valid
    }
    foreach ($key in $kill,$give) {
        $data.CompletedObjectives = @($key)
        Test-ThreatCase -Reject "completed $key"
        $data.CompletedObjectives = @()
        foreach ($field in 'ObjectiveProgress','ObjectiveProgressTarget') {
            $valid = $data[$field][$key]
            $data[$field].Remove($key)
            Test-ThreatCase -Reject "missing $field $key"
            $data[$field][$key] = "$valid"
            Test-ThreatCase -Reject "string $field $key"
            $data[$field][$key] = $valid + 1
            Test-ThreatCase @reopen -Reject "changed $field $key"
            $data[$field][$key] = $valid
        }
    }
    $data.ObjectiveProgress[$give] = 0
    Test-ThreatCase @reopen -Reject 'lost saved Give'
    $data.ObjectiveProgress[$give] = 1
    Test-ThreatCase @reopen
    Test-ThreatWrapper
    Test-ThreatWrapper -TestSecond
    Write-Host 'PASS synthetic threat wrapper isolation, profile handoff and failure handling.'
    Write-Host 'PASS synthetic Threat Assessment delivery, paired cell identity, checkpoint and reopen evidence.'
} finally {
    $target = Get-Item -LiteralPath $root
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic threat path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
