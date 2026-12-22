# Use generated files only. StoreRestart is a stub, the account reader is real.
$ErrorActionPreference = 'Stop'
$build = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$leaf = 'blocked-handoff-' + [guid]::NewGuid().ToString('N')
$fakeRoot = (New-Item -ItemType Directory -Path (Join-Path $build.FullName $leaf)).FullName
$fakeProject = "$fakeRoot/ModDev/Coop"
$fakeTests = [IO.Directory]::CreateDirectory("$fakeProject/tests").FullName
$fakeLab = [IO.Directory]::CreateDirectory("$fakeProject/build/lab").FullName
$fakePlugin = "$fakeProject/build/RetubedCoop.dll"
$inherited = @{}
$interference = 'RETUBED_COOP_TRIAL_UNKNOWN_TEST','RETUBED_COOP_TRIAL_PURCHASE',
    'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB'
$cashProduct = [uint32]2947660260

function Write-TrialAccount([string]$File,[guid]$Owner,[int]$Balance) {
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($File))
    try {
        $writer.Write(0x31434352)
        $writer.Write($Owner.ToByteArray())
        $writer.Write($Balance)
        $writer.Write(0)
    } finally { $writer.Dispose() }
}

function Write-TrialLedger([string]$File,[guid[]]$Receipts) {
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($File))
    try {
        if (!$Receipts.Count) {
            $writer.Write(0x314B5453)
            $writer.Write(0)
            return
        }
        $writer.Write(0x334B5453)
        $writer.Write(0)
        $writer.Write($Receipts.Count)
        foreach ($token in $Receipts) {
            $writer.Write($token.ToByteArray())
            if ($issue -eq 'outlet' -and $token -eq $Receipts[1]) { $writer.Write('atm/ABCD0002/50') }
            else { $writer.Write('atm/ABCD0001/50') }
            $writer.Write($cashProduct)
            for ($n=0; $n -lt 6; $n++) { $writer.Write([float]0) }
            $writer.Write([float]1)
        }
    } finally { $writer.Dispose() }
}

function Write-TrialPair([guid]$Id,[switch]$Recovered) {
    $authority = "$fakeLab/PairHost/profiles/$Id/coop"
    $peer = "$fakeLab/PairGuest/profiles/$Id/coop"
    $folder = "$authority/slot-1"
    $signals = "$fakeLab/purchase-$Id"
    foreach ($p in $peer,"$folder/host","$folder/guests",$signals) {
        $null = [IO.Directory]::CreateDirectory($p)
    }
    [IO.File]::WriteAllBytes("$authority/player.id",$actorA.ToByteArray())
    [IO.File]::WriteAllBytes("$peer/player.id",$actorB.ToByteArray())
    $scopeId = if ($Recovered -and $issue -eq 'campaign') { [guid]::NewGuid() } else { $campaignId }
    [IO.File]::WriteAllBytes("$folder/campaign.id",$scopeId.ToByteArray())
    $seller = "$folder/host/$($actorA.ToString('N')).account"
    $buyer = "$folder/guests/$($actorB.ToString('N')).account"
    $funds = if (!$Recovered) { 0 } elseif ($issue -eq 'duplicate') { 100 } else { 50 }
    Write-TrialAccount $seller $actorA $funds
    Write-TrialAccount "$seller.bak" $actorA $(if (!$Recovered -or $issue -eq 'hostBackup') { 100 } else { 0 })
    Write-TrialAccount $buyer $actorB $(if ($Recovered -and $issue -eq 'guestCredit') { 50 } else { 0 })
    Write-TrialAccount "$buyer.bak" $actorB $(if ($Recovered -and $issue -eq 'guestBackup') { 50 } else { 0 })
    $receipts = @($saleA,$saleB)
    $commit = $saleA.ToString('N') + ',' + $saleB.ToString('N') + ' ' + $cashProduct
    if (!$Recovered) {
        Write-TrialLedger "$folder/stores.bin" $receipts
        Write-TrialLedger "$folder/stores.bin.bak" @()
        if ($issue -eq 'commit') { $commit += ' ' }
    } else {
        Write-TrialLedger "$folder/stores.bin" @()
        if ($issue -eq 'receipt') { $receipts[1] = [guid]::NewGuid() }
        Write-TrialLedger "$folder/stores.bin.bak" $receipts
    }
    [IO.File]::WriteAllText("$signals/committed",$commit)
    if ($Recovered) {
        [IO.File]::WriteAllText("$signals/observed","$cashProduct")
        $coin = switch ($issue) {
            'zero' { '0' }
            'overflow' { '4294967296' }
            'padded' { '017' }
            default { '17' }
        }
        [IO.File]::WriteAllText("$signals/blocked","$coin $cashProduct")
        [IO.File]::WriteAllText("$signals/finished",'seen')
        if ($issue -eq 'collected') { [IO.File]::WriteAllText("$signals/collected","$cashProduct") }
    }
}

function Test-BlockedCase([string]$issue,[string]$Failure,[switch]$BeforeReader) {
    $eventsSeen = [Collections.Generic.List[string]]::new()
    $fixtureId = [guid]::NewGuid()
    $restoredId = [guid]::NewGuid()
    $actorA,$actorB,$campaignId,$saleA,$saleB = 1..5 | ForEach-Object { [guid]::NewGuid() }
    Write-TrialPair $fixtureId
    $rejected = $false
    try { $proofOutput = @(& "$fakeTests/CheckBlockedHandoff.ps1" -ResumeFixture $fixtureId 6>&1) }
    catch {
        if (!$Failure -or $_.Exception.Message -cnotmatch $Failure) { throw }
        $rejected = $true
    }
    if ($Failure -and !$rejected) { throw "Accepted invalid handoff case $issue." }
    if (!$Failure -and @([string[]]$proofOutput -ceq 'PASS blocked ATM handoff from one unchanged interruption.').Count -ne 1) {
        throw 'Missing blocked handoff proof.'
    }
    if (@($eventsSeen -ceq 'read').Count -ne [int](!$BeforeReader) -or
        (!$BeforeReader -and ($eventsSeen[0] -cne 'guard' -or $eventsSeen[-1] -cne 'finally'))) {
        throw "Unexpected guarded replay count for $issue."
    }
    foreach ($key in $interference) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'inherited') { throw "Lost $key for $issue." }
    }
    [IO.File]::Open($fakePlugin,'Open','ReadWrite','None').Dispose()
}

try {
    foreach ($key in @('RETUBED_ROOT') + $interference) {
        $inherited[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,'inherited')
    }
    $env:RETUBED_ROOT = $fakeRoot
    [IO.File]::WriteAllBytes($fakePlugin,[byte[]]@(1,2,3))
    Copy-Item -LiteralPath "$PSScriptRoot/CheckBlockedHandoff.ps1","$PSScriptRoot/VerifyRestartAccounts.ps1" -Destination $fakeTests
    Set-Content -LiteralPath "$fakeTests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $fakeRoot) { throw 'Wrong installation.' }
    'synthetic-root'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if ($Roots -notcontains 'synthetic-root') { throw 'Wrong guard roots.' }
    $eventsSeen.Add('guard')
    try { & $Action } finally { $eventsSeen.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeTests/StoreRestart.ps1" -Value @'
[CmdletBinding()]
param([switch]$Handoff,[switch]$BlockedHandoff,[guid]$ResumeFixture,[hashtable]$BundleResult)
if (!$Handoff -or !$BlockedHandoff -or $ResumeFixture -ne $fixtureId -or
    $null -eq $BundleResult -or $BundleResult.Count) { throw 'Invalid blocked handoff arguments.' }
if ((Get-ChildItem Env:RETUBED_COOP_TRIAL_*) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB) -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT)) { throw 'Inherited trial state.' }
if ($env:OS -eq 'Windows_NT') {
    $locked = $false
    try { [IO.File]::Open($fakePlugin,'Open','Write','ReadWrite').Dispose() }
    catch [IO.IOException] { $locked = $true }
    if (!$locked) { throw 'Unpinned plugin.' }
}
$eventsSeen.Add('read')
if ($issue -eq 'failure') { throw 'Synthetic handoff failure.' }
if ($issue -eq 'tamper') {
    [IO.File]::WriteAllText("$fakeLab/PairGuest/profiles/$fixtureId/coop/extra",'synthetic')
}
Write-TrialPair $restoredId -Recovered
$BundleResult.Fixture = if ($issue -eq 'wrongSource') { [guid]::NewGuid() } else { $fixtureId }
$BundleResult.Recovered = if ($issue -eq 'reused') { $fixtureId } else { $restoredId }
'@
    Test-BlockedCase valid
    $invalid = '^Invalid ATM |^ATM source changed\.|^Unsafe ATM '
    foreach ($case in 'commit','outlet') { Test-BlockedCase $case $invalid -BeforeReader }
    foreach ($case in 'reused','wrongSource','tamper','campaign','receipt','duplicate','guestCredit',
        'hostBackup','guestBackup','zero','overflow','padded','collected') {
        Test-BlockedCase $case $invalid
    }
    Test-BlockedCase failure '^Synthetic handoff failure\.$'
    Write-Host 'PASS blocked handoff source, receipts, balances, failure isolation and environment restoration.'
} finally {
    foreach ($key in $inherited.Keys) {
        if ($null -eq $inherited[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$inherited[$key]) }
    }
    $target = Get-Item -LiteralPath $fakeRoot
    if ($target.Parent.FullName -ne $build.FullName -or $target.Name -ne $leaf -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe synthetic handoff directory.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
