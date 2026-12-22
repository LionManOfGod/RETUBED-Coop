# One disposable host, buyer and replacement buyer. Archive replay never starts the game.
[CmdletBinding()]
param([datetime]$VerifySince,[datetime]$VerifyUntil)
$ErrorActionPreference = 'Stop'
if ($PSBoundParameters.ContainsKey('VerifyUntil') -and
    (!$PSBoundParameters.ContainsKey('VerifySince') -or $VerifyUntil -le $VerifySince)) {
    throw 'Supply an earlier -VerifySince with -VerifyUntil.'
}
if ($PSBoundParameters.ContainsKey('VerifySince')) {
    $window = @{VerifySince=$VerifySince}
    if ($PSBoundParameters.ContainsKey('VerifyUntil')) { $window.VerifyUntil = $VerifyUntil }
    & "$PSScriptRoot/GuestRestart.ps1" -ColdReturn -ShortSlides -TradeHand @window
    return
}
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Expected the installation beside ModDev.'
}
$plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
try {
    & "$PSScriptRoot/GuestRestart.ps1" -ColdReturn -ShortSlides -TradeHand
} finally { $plugin.Dispose() }
