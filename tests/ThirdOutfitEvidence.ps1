$ErrorActionPreference='Stop'
$id=[guid]::NewGuid()
$layout='[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=6B28D79E'
$who='owner=11 seq=4294967295 stamp=4294967294'
$bits=4061
$wear='[ThirdWear] seq=4294967295 stamp=4294967294 rig=True belt=False beltIdentity=True beltPistol=True pack=True head=False destroyed=True'
$logs=@{
    Host=@("[Third] Bound role=Host player=10 port=28761 session=$id",
        '[Third] Roster host=10 guest=11 observer=12',$layout,
        "[Third] receipt $who mask=$bits")
    Guest=@("[Third] Bound role=Guest player=11 port=31001 session=$id",$layout)
    Observer=@("[Third] Bound role=Observer player=12 port=31002 session=$id",$layout,
        "[Third] rendered $who rightStack=2",$wear,"[Third] removed $who mask=$bits",
        '[Third] returned owner=11 seq=0 stamp=2','[Third] PASS observer tracking')
}
$tokens=@{}
foreach ($i in 0..5) {
    if ($i -lt 4) { $tokens[$i]=[string]($i+10) }
    $logs.Guest+="[OutfitLoss] cleared seq=4294967295 token=$($i+10)"
    $logs.Host+="[Third] drop owner=11 seq=4294967295 index=$i token=$($i+10)"
}
function Test-ViewerProof($sample) {
    & "$PSScriptRoot/VerifyThirdOutfit.ps1" -Logs $sample -Session $id -Sequence 4294967295 -Stamp 4294967294 -Owner 11 -Tokens $tokens 6>$null
}
Test-ViewerProof $logs
# Mesh availability can vary. Identity, the holstered pistol and destruction remain mandatory.
$visible=$logs.Clone()
$visible.Observer=$logs.Observer.Clone()
$visible.Observer[3]=$wear.Replace('belt=False','belt=True').Replace('head=False','head=True')
Test-ViewerProof $visible
function Assert-InvalidProof($sample,[string]$Reason) {
    try { Test-ViewerProof $sample } catch { return }
    throw "Accepted $Reason"
}
function Assert-Rejected([string]$Role,[int]$Position,[string]$Replacement) {
    $sample=$logs.Clone()
    $sample[$Role]=$logs[$Role].Clone()
    $sample[$Role][$Position]=$Replacement
    Assert-InvalidProof $sample "altered $Role event at $Position"
}
foreach ($role in $logs.Keys) {
    for ($i=0;$i -lt $logs[$role].Count;$i++) { Assert-Rejected $role $i 'missing' }
}
Assert-Rejected Observer 0 ($logs.Observer[0].Replace('31002','31001'))
Assert-Rejected Observer 5 ($logs.Observer[5].Replace('seq=0','seq=4294967295'))
Assert-Rejected Observer 5 ($logs.Observer[5].Replace('stamp=2','stamp=4294967293'))
Assert-Rejected Observer 4 ($logs.Observer[4].Replace('owner=11','owner=12'))
Assert-Rejected Observer 4 ($logs.Observer[4].Replace("$bits",'192'))
Assert-Rejected Observer 3 ($wear.Replace('seq=4294967295','seq=0'))
Assert-Rejected Observer 3 ($wear.Replace('stamp=4294967294','stamp=4294967293'))
foreach ($field in 'rig','beltIdentity','beltPistol','pack','destroyed') {
    Assert-Rejected Observer 3 ($wear.Replace("$field=True","$field=False"))
}
foreach ($field in 'head','belt') {
    Assert-Rejected Observer 3 ($wear.Replace("$field=False","$field=unknown"))
}
# A valid observer marker on the wrong peer must still fail.
foreach ($role in 'Host','Guest','Observer') {
    $sample=$logs.Clone()
    $sample[$role]=$logs[$role]+@($wear)
    Assert-InvalidProof $sample "an extra ThirdWear on $role"
}
$duplicate=$logs.Clone()
$duplicate.Observer=$logs.Observer[0,1,2,3,3,4,5,6]
Assert-InvalidProof $duplicate 'duplicated wearable destruction inside the valid window'
foreach ($positions in @((0,1,3,2,4,5,6),(0,1,2,4,3,5,6))) {
    $sample=$logs.Clone()
    $sample.Observer=$logs.Observer[$positions]
    Assert-InvalidProof $sample 'wearable destruction outside the render-to-removal window'
}
# Agreement between peers alone is insufficient. Exercise missing, added
# and malformed bits on otherwise identical host and observer receipts.
foreach ($bad in '4060','4057','4053','4045','3997','4063','8157','0','04061','-1','4294967296','0xFDD') {
    $sample=$logs.Clone()
    foreach ($role in 'Host','Observer') {
        $sample[$role]=@($logs[$role] | ForEach-Object { $_.Replace("mask=$bits","mask=$bad") })
    }
    Assert-InvalidProof $sample "matching invalid mask $bad"
}
Assert-Rejected Guest 1 ($layout.Replace('rooms=14','rooms=13'))
Assert-Rejected Host 6 ($logs.Host[6].Replace('index=2','index=1'))
Assert-Rejected Host 5 ($logs.Host[5].Replace('token=11','token=10'))
Assert-Rejected Host 7 ($logs.Host[7].Replace('token=13','token=99'))
Write-Host 'PASS third-player transfer and wearable destruction proof, wraparound and rejected stale, missing, duplicated or mismatched events.'
