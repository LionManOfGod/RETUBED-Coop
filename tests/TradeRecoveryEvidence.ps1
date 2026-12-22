# Run the real orchestrator against an isolated copy with no game or user data.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'trade-recovery-' + [guid]::NewGuid().ToString('N')
$fixture = New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)
$previousRoot = $env:RETUBED_ROOT

function Test-RecoveryWrapper([hashtable]$Options, [string]$Fault, [string]$Reject) {
    $steps = [Collections.Generic.List[string]]::new()
    $buyerProfile = [guid]::NewGuid()
    $mode = if ($Options.PendingExtraction) { 'PendingExtraction' }
            elseif ($Options.ArmsOrder) { 'ArmsOrder' }
            elseif ($Options.CheckObjectives) { 'CheckObjectives' }
    foreach ($side in 'Host','Guest') {
        $folder = [IO.Directory]::CreateDirectory("$fakeBuild/lab/Pair$side/BepInEx/plugins")
        $destination = Join-Path $folder.FullName 'RetubedCoop.dll'
        Copy-Item -LiteralPath $dummy -Destination $destination -Force
        if ($Fault -eq $side) { [IO.File]::AppendAllText($destination,'wrong copy') }
    }
    $message = $null
    $output = @()
    try { $output = @(& "$scripts/CheckTradeRecovery.ps1" @Options 6>&1) }
    catch {
        $message = $_.Exception.Message
        if (!$Reject -or $message -cne $Reject) { throw }
    }
    if ($Reject -and !$message) { throw "Expected failure in $Fault." }
    $expected = switch ($Fault) {
        'flags' { '' }
        'restart' { 'roots guard restart finally' }
        'missing' { 'roots guard restart finally' }
        default { 'roots guard restart reopen finally' }
    }
    if (($steps -join ' ') -cne $expected) { throw "Unexpected recovery steps for $Fault ($steps)." }
    if (!$Reject -and @([string[]]$output -ceq "PASS host and guest RetubedCoop.dll match the pinned build SHA256=$sha").Count -ne 1) {
        throw 'Missing pinned plugin proof.'
    }
    # The wrapper must release the build on both successful and failed steps.
    [IO.File]::Open($dummy,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None).Dispose()
}

try {
    $env:RETUBED_ROOT = $fixture.FullName
    $scripts = [IO.Directory]::CreateDirectory("$($fixture.FullName)/ModDev/Coop/tests").FullName
    $fakeBuild = [IO.Directory]::CreateDirectory("$($fixture.FullName)/ModDev/Coop/build").FullName
    $dummy = Join-Path $fakeBuild 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](0,7,128,255))
    $sha = (Get-FileHash -LiteralPath $dummy -Algorithm SHA256).Hash
    Copy-Item -LiteralPath "$PSScriptRoot/CheckTradeRecovery.ps1" -Destination $scripts
    Set-Content -LiteralPath "$scripts/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $fixture.FullName) { throw 'Unexpected synthetic install root.' }
    $steps.Add('roots')
    'synthetic-save'
    'synthetic-vault'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'synthetic-save,synthetic-vault') { throw 'Wrong guard roots.' }
    $steps.Add('guard')
    try { & $Action } finally { $steps.Add('finally') }
}
function Assert-BuildPinned {
    if ($env:OS -ne 'Windows_NT') { return }
    try { [IO.File]::Open($dummy,[IO.FileMode]::Open,[IO.FileAccess]::Write,[IO.FileShare]::ReadWrite).Dispose() }
    catch [IO.IOException] { return }
    throw 'Pinned build allowed writing during recovery.'
}
'@
    Set-Content -LiteralPath "$scripts/GuestRestart.ps1" -Value @'
[CmdletBinding()]
param([switch]$TradePark,[switch]$ColdReturn,[switch]$ShortSlides,[switch]$TradeExtract,
      [switch]$InterruptExtract,[switch]$PendingExtraction,[switch]$CheckObjectives,[switch]$ArmsOrder,
      [Parameter(Mandatory)][hashtable]$TradeResult)
$steps.Add('restart')
Assert-BuildPinned
if (!$TradePark -or !$ColdReturn -or !$ShortSlides -or !$TradeExtract -or $TradeResult.Count -or
    $InterruptExtract.IsPresent -ne [bool]($Options.InterruptExtract -or $Options.PendingExtraction) -or
    $PendingExtraction.IsPresent -ne [bool]$Options.PendingExtraction -or
    $CheckObjectives.IsPresent -ne [bool]$Options.CheckObjectives -or
    $ArmsOrder.IsPresent -ne [bool]$Options.ArmsOrder) { throw 'Incorrect guest restart flags.' }
if ($Fault -eq 'restart') { throw 'Synthetic restart failed.' }
$TradeResult.Profile = $buyerProfile
if ($Fault -ne 'missing') { $TradeResult.TradeSeed = -42 }
if ($mode) { $TradeResult[$mode] = $true }
'@
    Set-Content -LiteralPath "$scripts/ReopenTrade.ps1" -Value @'
[CmdletBinding()]
param([guid]$Profile,[int]$TradeSeed,[switch]$PendingExtraction,[switch]$CheckObjectives,[switch]$ArmsOrder)
$steps.Add('reopen')
Assert-BuildPinned
if ($Profile -ne $buyerProfile -or $TradeSeed -ne -42 -or
    $PSBoundParameters.Count -ne (2 + [int][bool]$mode) -or
    ($mode -and (!$PSBoundParameters.ContainsKey($mode) -or !$PSBoundParameters[$mode]))) {
    throw 'Incorrect reopen handoff.'
}
if ($Fault -eq 'reopen') { throw 'Synthetic reopen failed.' }
'@
    Test-RecoveryWrapper @{}
    Test-RecoveryWrapper @{ InterruptExtract=$true }
    Test-RecoveryWrapper @{ PendingExtraction=$true }
    foreach ($flag in 'CheckObjectives','ArmsOrder') {
        Test-RecoveryWrapper @{ $flag=$true }
        Test-RecoveryWrapper @{ $flag=$true; InterruptExtract=$true }
    }
    Test-RecoveryWrapper @{ ArmsOrder=$true; CheckObjectives=$true } flags 'Use -ArmsOrder separately.'
    Test-RecoveryWrapper @{ ArmsOrder=$true; PendingExtraction=$true } flags 'Use -ArmsOrder separately.'
    Test-RecoveryWrapper @{ CheckObjectives=$true; PendingExtraction=$true } flags 'The pending cutoff precedes objective credit.'
    foreach ($side in 'Host','Guest') {
        Test-RecoveryWrapper @{} $side "Trade recovery $side plugin differs from the original build."
    }
    Test-RecoveryWrapper @{} restart 'Synthetic restart failed.'
    Test-RecoveryWrapper @{} missing 'Missing verified purchase for restart.'
    Test-RecoveryWrapper @{ ArmsOrder=$true } reopen 'Synthetic reopen failed.'
    Write-Host 'PASS isolated trade recovery modes, guard scope, handoff, build identity and failure handling.'
} finally {
    $env:RETUBED_ROOT = $previousRoot
    $target = Get-Item -LiteralPath $fixture.FullName
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic recovery path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
