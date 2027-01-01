[CmdletBinding()]
param(
    [Parameter(Mandatory)][AllowEmptyString()][string[]]$Lines,
    [Parameter(Mandatory)][guid]$Profile,
    [Parameter(Mandatory)][guid]$Key,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$Hash,
    [Parameter(Mandatory)][ValidateRange(0,65535)][ValidateScript({ (($_ -shr 5) -band 31) -in (@(0) + 5..30) })][int]$Mask,
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Stage
)
$ErrorActionPreference = 'Stop'
$token = $Key.ToString('N')
$events = @($Lines -cmatch '^\[Recomp\] user data folder |^\[Transit\] (PASS staged guest|Recovered verified staged|Resuming |Retired checkpoint)')
if ($events.Count -ne 5 -or
    $events[0] -notmatch ('^\[Recomp\] user data folder \(-recomp-userdata\): .+[\\/]PairGuest[\\/]profiles[\\/]' + $Profile + '$') -or
    $events[1] -cne "[Transit] PASS staged guest rejected mask=$($Mask -bxor 16) kept=$Mask key=$token sha=$Hash" -or
    $events[2] -cne "[Transit] Recovered verified staged checkpoint step=$Stage host=False" -or
    !$events[3].StartsWith("[Transit] Resuming $token step=$Stage seed=") -or
    $events[4] -cne '[Transit] Retired checkpoint after layout agreement.') {
    throw 'Invalid staged guest replay evidence.'
}
Write-Host 'PASS guest rejected a conflicting merchant mask before promoting the same checkpoint.'
