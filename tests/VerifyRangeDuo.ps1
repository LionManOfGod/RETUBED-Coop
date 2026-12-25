# Replay only the interleaved course and Hub return. The launcher verifies the other layouts.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Profile,
    [Parameter(Mandatory)][string]$HostLog,
    [Parameter(Mandatory)][string]$GuestLog
)
$ErrorActionPreference = 'Stop'
if ($Profile -eq [guid]::Empty) { throw 'Invalid duo profile.' }
foreach ($role in 'Host','Guest') {
    $guest = $role -eq 'Guest'
    $path = if ($guest) { $GuestLog } else { $HostLog }
    $lines = Get-Content -LiteralPath $path
    $folder = @($lines -cmatch '^\[Recomp\] user data folder ')
    if ($folder.Count -ne 1 -or $folder[0] -cnotmatch "[\\/]Pair$role[\\/]profiles[\\/]$Profile$" -or
        $lines -match '^(?:\[(?:Error|Fatal)\s*:[^\]]+\]\s*)?[\w.]*Exception:|^\[Sandbox\] PASS shared guest score ') {
        throw "Invalid duo $role launch."
    }
    $events = @($lines -cmatch '^\[Duo\]|^\[Sandbox\] (PASS (guest lifted equipped pistol|shared guest inside)|Return requested via )|^\[Info\s+:Multiplayer by LionManOfGod\] PASS sandbox return')
    $expected = @(
        '\[Sandbox\] PASS guest lifted equipped pistol (?<id>[1-9]\d*)'
        if (!$guest) {
            '\[Duo\] guest inside shots=1 outside=0'
            '\[Sandbox\] PASS shared guest inside and dry fire unchanged'
            '\[Duo\] host outside shots=2 outside=1'
            '\[Duo\] moved shots=2 outside=1'
            '\[Duo\] guest outside shots=3 outside=2'
            '\[Duo\] host inside shots=4 outside=2'
        }
        '\[Duo\] PASS result id=(?<id>[1-9]\d*) revision=(?<revision>[1-9]\d*) shots=4 outside=2 points=-?\d+ penalties=[1-9]\d* total=-?\d+'
        if ($guest) {
            '\[Duo\] PASS guest dismissed ms=(?<wait>\d+) updates=(?<updates>\d+)'
        } else {
            '\[Duo\] PASS host kept card ms=(?<wait>\d+)'
            '\[Duo\] fresh setup shots=0 outside=0'
        }
        '\[Duo\] PASS idle id=(?<id>[1-9]\d*) revision=(?<next>[1-9]\d*) owner=[1-9]\d* epoch=[1-9]\d*'
        if ($guest) { '\[Sandbox\] Return requested via wrist menu' }
        '\[Info\s+:Multiplayer by LionManOfGod\] PASS sandbox return with unchanged account'
    )
    if ($events.Count -ne $expected.Count) { throw "Invalid duo $role event count." }
    $values = @{}
    for ($i=0; $i -lt $expected.Count; $i++) {
        if ($events[$i] -cnotmatch "^$($expected[$i])$") { throw "Invalid duo $role event order or value at $i." }
        foreach ($name in 'id','revision','next','wait','updates') {
            if (!$Matches.ContainsKey($name)) { continue }
            if ($values.ContainsKey($name) -and $values[$name] -cne $Matches[$name]) { throw "Invalid duo $role item." }
            $values[$name] = $Matches[$name]
        }
    }
    if ([uint32]$values.next -ne [uint32]$values.revision+1 -or
        ($guest -and ([int]$values.wait -lt 950 -or [int]$values.updates -lt 2)) -or
        (!$guest -and [int]$values.wait -lt 2500)) { throw "Invalid duo $role revision or card hold." }
    $shared = @($events -cmatch '^\[Duo\] PASS (result|idle) ')
    if (!$guest) { $baseline = $shared }
    elseif (Compare-Object $baseline $shared -SyncWindow 0 -CaseSensitive) { throw 'Invalid duo peer agreement.' }
}
Write-Host "PASS interleaved range score $Profile pistol=$($values.id) shots=4 outside=2 with local dismissal and reset."
