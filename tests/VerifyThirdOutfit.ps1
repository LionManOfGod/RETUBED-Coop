# Link the viewer's native render events to the host's receipt and guest clears.
[CmdletBinding()]
param([Parameter(Mandatory)][hashtable]$Logs,[guid]$Session,[uint32]$Sequence,
    [uint32]$Stamp,[uint64]$Owner,[hashtable]$Tokens)
$ErrorActionPreference='Stop'
if ($Session -eq [guid]::Empty -or !$Owner -or $Tokens.Count -ne 4) { throw 'Missing actor evidence.' }
$ids=@{}
$ports=@{}
$markers=@{}
foreach ($role in 'Host','Guest','Observer') {
    $events=@($Logs[$role] -match '^\[Third\]')
    if (!$events.Count -or $events[0] -cnotmatch "^\[Third\] Bound role=$role player=([1-9]\d*) port=([1-9]\d*) session=$Session$") {
        throw "Invalid $role binding."
    }
    $ids[$role]=[uint64]$Matches[1]
    $ports[$role]=[uint16]$Matches[2]
    $markers[$role]=$events
    $layout=@($Logs[$role] -cmatch '^\[Campaign\] Generated ')
    if ($layout.Count -ne 1 -or $layout[0] -cnotmatch ' rooms=[1-9]\d* layout=(?!00000000)[A-F0-9]{8}$' -or
        ($role -ne 'Host' -and $layout[0] -cne $expectedLayout)) { throw "Mismatched $role layout." }
    $expectedLayout=$layout[0]
}
if ($ids.Guest -ne $Owner -or $ports.Host -ne 28761 -or
    @($ids.Values | Sort-Object -Unique).Count -ne 3 -or @($ports.Values | Sort-Object -Unique).Count -ne 3 -or
    $markers.Guest.Count -ne 1 -or $markers.Host.Count -ne 9 -or $markers.Observer.Count -ne 5 -or
    $markers.Host[1] -cne "[Third] Roster host=$($ids.Host) guest=$Owner observer=$($ids.Observer)" -or
    [array]::IndexOf($Logs.Host,$markers.Host[1]) -ge [array]::IndexOf($Logs.Host,$expectedLayout) -or
    @($Logs.Observer -match '^\[OutfitLoss\]').Count) { throw 'Wrong third-player roster, port or role.' }
$identity="owner=$Owner seq=$Sequence stamp=$Stamp"
if ($markers.Host[2] -cnotmatch "^\[Third\] receipt $identity mask=([1-9]\d*)$") { throw 'Wrong host receipt.' }
$mask=[uint32]$Matches[1]
$seen=[Collections.Generic.HashSet[uint32]]::new()
[uint64]$bits=0
foreach ($line in $markers.Host[3..8]) {
    if ($line -cnotmatch "^\[Third\] drop owner=$Owner seq=$Sequence index=(0|[1-9]\d?) token=([1-9]\d*)$") {
        throw 'Unexpected transfer marker.'
    }
    $index=[int]$Matches[1]
    $token=[uint32]$Matches[2]
    if ($index -gt 5 -or !$seen.Add($token)) {
        throw 'Invalid or repeated transferred item.'
    }
    $bit=[uint64]1 -shl (6+$index)
    if ($bits -band $bit) { throw 'Repeated transfer slot.' }
    $bits=$bits -bor $bit
}
if (($bits -bor 29) -ne $mask) { throw 'Missing headwear, rig, belt, pack or personal drop bits.' }
$clears=@($Logs.Guest -cmatch '^\[OutfitLoss\] cleared ')
if ($clears.Count -ne 6) { throw 'Missing or repeated guest clear events.' }
foreach ($token in $seen) {
    if (@($clears -ceq "[OutfitLoss] cleared seq=$Sequence token=$token").Count -ne 1) {
        throw 'Observer transfer does not match guest clearance.'
    }
}
foreach ($token in $Tokens.Values) {
    if (!$seen.Contains([uint32]$token)) { throw 'Missing tracked recovery token.' }
}
$view=$markers.Observer
if ($view[1] -cne "[Third] rendered $identity rightStack=2" -or
    $view[2] -cne "[Third] removed $identity mask=$mask" -or
    $view[4] -cne '[Third] PASS observer tracking' -or
    $view[3] -cnotmatch "^\[Third\] returned owner=$Owner seq=([0-9]+) stamp=([0-9]+)$") {
    throw 'Missing ordered observer render, removal and return.'
}
$returnedSequence=[uint32]$Matches[1]
$returnedStamp=[uint32]$Matches[2]
$visuals=@($Logs.Observer -match '^\[ThirdWear\]')
if ($visuals.Count -ne 1 -or
    $visuals[0] -cnotmatch "^\[ThirdWear\] seq=$Sequence stamp=$Stamp rig=True belt=(True|False) beltIdentity=True beltPistol=True pack=True head=(True|False) destroyed=True$" -or
    [array]::IndexOf($Logs.Observer,$visuals[0]) -le [array]::IndexOf($Logs.Observer,$view[1]) -or
    [array]::IndexOf($Logs.Observer,$visuals[0]) -ge [array]::IndexOf($Logs.Observer,$view[2]) -or
    @($Logs.Host -match '^\[ThirdWear\]').Count -or @($Logs.Guest -match '^\[ThirdWear\]').Count) {
    throw 'Missing or unexpected wearable renderer and destruction proof.'
}
$delta=([long]$returnedSequence-$Sequence) -band 4294967295L
$elapsed=([long]$returnedStamp-$Stamp) -band 4294967295L
if (!$delta -or $delta -ge 2147483648L -or !$elapsed -or $elapsed -ge 2147483648L) {
    throw 'Stale observer return.'
}
Write-Host "PASS third player saw removal of six personal items and four worn slots at outfit $Sequence and a fresh return."
