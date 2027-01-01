# Synthetic evidence only. Do not import the launcher or open any live profile.
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot ("hand-evidence-" + [guid]::NewGuid().ToString('N'))
$original = [guid]::NewGuid()
$fresh = [guid]::NewGuid()
$info = '[Info   :Multiplayer by LionManOfGod] [Rejoin]'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
function Get-HandTestProfile([string]$Role, [guid]$Session) {
    $folder = [IO.Path]::GetFullPath("$lab/Pair$Role/profiles/$Session")
    "[Recomp] user data folder (-recomp-userdata): $folder"
}
$layout = '[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=6B28D79E'
$grip = 'id=36 epoch=1 hand=Right'
$hash = 'A0123456789BCDEF' * 4
$pistol = 'owner=18446744073709551615 seed=-41 id=36 epoch=1 fingerprint=' + $hash
$live = "$info PASS live facility tracking resumed."
$save = "$info Saved guest return ticket."
$wait = "[HandReturn] PASS waiting $grip"
$h = @(
    Get-HandTestProfile Host $original
    '[Trade] PASS reopened both accounts and matched all three weapon parts'
    '[TradePark] PASS locked withdrawal preserved both accounts and all shared roots.'
    '[TradePark] PASS withdrawal retry id=6 seed=-41'
    '[TradePark] PASS host right grip id=6 epoch=2'
    ('[TradePark] PASS hub ' + $pistol.Replace('id=36 epoch=1','id=6 epoch=2'))
    '[Carry] Saved Right content=213773794 parts=3 instance=-41'
    '[Carry] PASS durable travel checkpoint count=1'
    $layout
    '[Carry] PASS durable travel debit'
    '[Carry] Restored Right content=213773794 parts=3 instance=-41'
    "[TradePark] PASS restored $pistol"
    "[TradePark] PASS held $pistol"
    "[TradePark] PASS parked $pistol"
    "$info fresh process gapMs=29999 routes=1"
    $wait
    '[GripDeadline] PASS signed return id=36 ms=750'
    "[HandReturn] PASS rebound $grip"
    "[TradePark] PASS returned $pistol"
    '[Carry] Released 36 side=Right age=0 allowed=True right=0/0'
    '[GripDeadline] PASS released once id=36 epoch=2'
    $live
)
$w = @(
    Get-HandTestProfile Guest $original
    '[Trade] PASS loaded magazine, live chamber and suppressor preview'
    '[TradePark] PASS guest right grip id=6 epoch=2'
    $layout
    $save
    '[Rejoin] original pistol token=6 content=213773794 seed=771 chamber=3029506943'
    "[HandReturn] PASS writer $grip"
    "$info PASS quitting original guest."
)
$r = @(
    Get-HandTestProfile Guest $fresh
    $layout
    $save
    "$info Restored guest position and health."
    '[Disconnect] Restored personal M1911A1_7rd_Magazine seed=5 chamber= rounds=5 mounts='
    '[Disconnect] Restored personal M1911A1 seed=771 chamber=4 rounds=3 mounts=1'
    '[Disconnect] Restored personal M1911A1_7rd_Magazine seed=6 chamber= rounds=2 mounts='
    '[Disconnect] Restored personal MetalContainer_Small seed=7 chamber= rounds= mounts='
    $wait
    "[HandReturn] PASS following $grip"
    "$info PASS preserved guest damage and retained equipment."
    $live
)
function Assert-HandEvidence {
    param([string[]]$Server=$h,[string[]]$Writer=$w,[string[]]$Reader=$r,[guid]$Session=$original,[string]$Reject)
    $logs = @()
    foreach ($rows in (,$Server + (,$Writer) + (,$Reader))) {
        $path = Join-Path $dir "$($logs.Count).log"
        Set-Content -LiteralPath $path -Value $rows -Encoding ASCII
        $logs += Get-Item -LiteralPath $path
    }
    try {
        $actual = & "$PSScriptRoot/VerifyHandReturn.ps1" -Logs $logs -Profile $Session
    } catch {
        if (!$Reject -or !$_.Exception.Message.StartsWith($Reject)) { throw }
        return
    }
    if ($Reject -or $actual -ne $original) { throw "Unexpected shared-hand acceptance ($Reject)." }
}

$null = New-Item -ItemType Directory -Path $dir
try {
    Assert-HandEvidence
    Assert-HandEvidence -Server ($h -replace 'ms=750','ms=751') -Reject 'Missing or invalid signed grip'
    Assert-HandEvidence -Server ($h + '[GripDeadline] PASS released once id=36 epoch=2') -Reject 'Missing or invalid signed grip'
    Assert-HandEvidence -Server ($h -replace '29999','3000')
    Assert-HandEvidence -Reader ($r -replace 'PairGuest','other/PairGuest') -Reject 'Unexpected shared-hand profile root'
    Assert-HandEvidence -Server ($h -replace 'PairHost','other/PairHost') -Reject 'Unexpected shared-hand profile root'
    Assert-HandEvidence -Writer ($w -replace 'PairGuest','other/PairGuest') -Reject 'Unexpected shared-hand profile root'
    Assert-HandEvidence -Writer ($w -replace 'PairGuest','PairHost') -Reject 'Missing shared-hand profile'
    Assert-HandEvidence -Reader ($r[1,0,2,3,4,5,6,7]) -Reject 'Missing shared-hand facility'
    Assert-HandEvidence -Server ($h -replace '6B28D79E','00000000') -Writer ($w -replace '6B28D79E','00000000') -Reader ($r -replace '6B28D79E','00000000') -Reject 'Missing shared-hand facility'
    Assert-HandEvidence -Session $fresh -Reject 'Wrong shared-hand profiles'
    Assert-HandEvidence -Reader ($r -replace "$fresh","$original") -Reject 'Wrong shared-hand profiles'
    Assert-HandEvidence -Reader ($r -replace '6B28D79E','6B28D79F') -Reject 'Missing shared-hand facility'
    Assert-HandEvidence -Server ($h -replace '29999','30000') -Reject 'Expected an early hand'
    Assert-HandEvidence -Server ($h -replace '29999','2999') -Reject 'Expected an early hand'
    Assert-HandEvidence -Writer ($w -replace 'seed=771','seed=-41') -Reject 'Ambiguous private'
    Assert-HandEvidence -Server ($h -replace 'held owner','holstered owner') -Reject 'Invalid shared-hand stage'
    Assert-HandEvidence -Server ($h -replace 'parked owner=\d+','parked owner=44') -Reject 'Changed buyer'
    Assert-HandEvidence -Server ($h -replace 'parked (.*)epoch=1','parked $1epoch=2') -Reject 'Changed facility'
    Assert-HandEvidence -Server ($h -replace 'returned (.*)id=36','returned $1id=37') -Reject 'Changed facility'
    Assert-HandEvidence -Server ($h -replace 'returned (.*)fingerprint=A','returned $1fingerprint=B') -Reject 'Changed buyer'
    Assert-HandEvidence -Reader ($r + '[Trade] panel step=0') -Reject 'Unexpected hand'
    Assert-HandEvidence -Server ($h + '[Tube] PASS private extraction id=36') -Reject 'Unexpected hand'
    Assert-HandEvidence -Writer ($w + '[BuyerDraw] PASS drawn id=36') -Reject 'Unexpected hand'
    Assert-HandEvidence -Reader ($r -replace 'seed=771 ', 'seed=-41 ') -Reject 'Unexpected hand'
    Assert-HandEvidence -Reader ($r + '[Disconnect] Restored personal M1911A1') -Reject 'Unexpected hand'
    $escrow = 'Invalid shared-hand travel'
    foreach ($i in 6,7,9,10) {
        Assert-HandEvidence -Server ($h -cne $h[$i]) -Reject $escrow
        Assert-HandEvidence -Server ($h + $h[$i]) -Reject $escrow
    }
    Assert-HandEvidence -Server ($h[0..5] + $h[7,6] + $h[8..21]) -Reject $escrow
    Assert-HandEvidence -Server ($h[0..7] + $h[9,8] + $h[10..21]) -Reject $escrow
    Assert-HandEvidence -Server ($h[0..8] + $h[10,9] + $h[11..21]) -Reject $escrow
    Assert-HandEvidence -Server ($h -replace 'checkpoint count=1','checkpoint count=2') -Reject $escrow
    Assert-HandEvidence -Server ($h -replace 'parts=3','parts=2') -Reject $escrow
    Assert-HandEvidence -Server ($h -replace 'instance=-41','instance=771') -Reject $escrow
    Assert-HandEvidence -Server ($h -replace 'content=213773794','content=222') -Reject $escrow
    Assert-HandEvidence -Server ($h -replace 'Saved Right','Saved Left') -Reject $escrow
    Assert-HandEvidence -Writer ($w + $h[6]) -Reject $escrow
    Assert-HandEvidence -Reader ($r + $h[9]) -Reject $escrow
    Assert-HandEvidence -Server ($h + $h[19]) -Reject $escrow
    Assert-HandEvidence -Server ($h -cne $h[19]) -Reject $escrow
    $cleanup = 'Unexpected shared-hand cleanup'
    Assert-HandEvidence -Writer ($w + "Can't add component to object that is being destroyed.") -Reject $cleanup
    Assert-HandEvidence -Reader ($r + '  at Footlong.Throwable.GetFinalThrowVelocity (') -Reject $cleanup
    Assert-HandEvidence -Server ($h + '  at Footlong.VirtualJoint.ResetToLockedPose (') -Reject $cleanup
    Assert-HandEvidence -Server ($h + '  at Footlong.Content.VisualEffectDef.ReleasePrefab (') -Reject $cleanup
    $order = 'Invalid shared-hand event'
    Assert-HandEvidence -Server ($h[0..13] + $h[15,14] + $h[16..21]) -Reject $order
    Assert-HandEvidence -Server ($h[0..14] + $h[17,16,15] + $h[18..21]) -Reject $order
    Assert-HandEvidence -Server ($h + $wait) -Reject $order
    Assert-HandEvidence -Writer ($w -replace 'hand=Right','hand=Left') -Reject $order
    Assert-HandEvidence -Writer ($w -replace 'id=36','id=6') -Reject $order
    Assert-HandEvidence -Reader ($r -replace 'following id=36','following id=37') -Reject $order
    Assert-HandEvidence -Reader ($r -replace 'epoch=1','epoch=2') -Reject $order
    Assert-HandEvidence -Reader ($r -cne $wait) -Reject $order
    Assert-HandEvidence -Reader ($r[0..3] + $r[5,4,6,7]) -Reject $order
    Assert-HandEvidence -Reader ($r[0..4] + $r[6,5,7]) -Reject $order
    Assert-HandEvidence -Writer ($w[0..5] + $w[7,6]) -Reject $order
    Write-Host 'PASS synthetic shared-hand identity, order, ownership, lease, loadout and timing checks.'
} finally {
    foreach ($n in 0..2) {
        $path = Join-Path $dir "$n.log"
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    }
    Remove-Item -LiteralPath $dir -Force
}
