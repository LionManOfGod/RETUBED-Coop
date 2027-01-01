# Only exercise the log verifier. Never import the launcher's top-level code.
$ErrorActionPreference = 'Stop'
$errors = $null
$tree = [System.Management.Automation.Language.Parser]::ParseFile(
    "$PSScriptRoot/GuestRestart.ps1", [ref]$null, [ref]$errors)
if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
$definitions = @($tree.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Assert-ParkedTrade'
}, $true))
if ($definitions.Count -ne 1) { throw 'Expected one parked trade proof function.' }

$folder = Join-Path ([IO.Path]::GetTempPath()) ('RetubedTrade-' + [guid]::NewGuid().ToString('N'))
$proof = Join-Path $folder 'Proof.ps1'
$profileId = [guid]::NewGuid()
$generate = '[Campaign] Generated seed=-2000510018 level=UpperReach rooms=24 layout=6B28D79E'
$hash = '0123456789ABCDEF' * 4
$info = '[Info   :Multiplayer by LionManOfGod]'
$hostLines = @(
    "[Recomp] user data folder (-recomp-userdata): $folder/PairHost/profiles/$profileId"
    '[Trade] PASS reopened both accounts and matched all three weapon parts'
    '[TradePark] PASS locked withdrawal preserved both accounts and all shared roots.'
    '[TradePark] PASS withdrawal retry id=7 seed=-42'
    '[TradePark] PASS host right grip id=7 epoch=2'
    "[TradePark] PASS hub owner=100 seed=-42 id=7 epoch=2 fingerprint=$hash"
    $generate
    "[TradePark] PASS restored owner=100 seed=-42 id=36 epoch=1 fingerprint=$hash"
    "[TradePark] PASS holstered owner=100 seed=-42 id=36 epoch=2 fingerprint=$hash"
    "[TradePark] PASS parked owner=100 seed=-42 id=36 epoch=2 fingerprint=$hash"
    "$info [Rejoin] fresh process gapMs=25000 routes=1"
    "[TradePark] PASS returned owner=100 seed=-42 id=36 epoch=2 fingerprint=$hash"
)
$guestLines = @(
    '[Trade] PASS loaded magazine, live chamber and suppressor preview'
    '[TradePark] PASS guest right grip id=7 epoch=2'
    $generate
    "$info [TradePark] PASS holstered shared pistol id=36 epoch=2"
)
$lateHost = @(
    $hostLines[0..9]
    "[TradePark] PASS released owner=0 seed=-42 id=36 epoch=3 fingerprint=$hash"
    "$info [Rejoin] fresh process gapMs=30000 routes=1"
    "[TradePark] PASS returned owner=0 seed=-42 id=36 epoch=3 fingerprint=$hash"
)
$profilePrefix = "[Recomp] user data folder (-recomp-userdata): $folder/PairGuest/profiles"
$privateDrop = '[Disconnect] Restored personal M1911A1 seed=771 chamber=3029506943 rounds=3 mounts=1'
$lateWriter = @("$profilePrefix/$profileId") + $guestLines + '[Disconnect] Sent personal pistol index=3 seed=771'
$lateReader = @(
    "$profilePrefix/$([guid]::NewGuid())"
    '[Rejoin] Restored private gear count=0 loose=0'
    "$info [Rejoin] PASS preserved guest damage and eight drop receipts."
    "$info [Rejoin] PASS live facility tracking resumed."
)

$pickupHost = @(
    $lateHost[0..10]
    "[TradePark] PASS taken owner=200 seed=-42 id=36 epoch=3 fingerprint=$hash"
    $lateHost[11]
    "[TradePark] PASS returned owner=200 seed=-42 id=36 epoch=3 fingerprint=$hash"
    '[TradePark] PASS native host right grip id=36 epoch=3 shots=0'
)
$pickupReader = @(
    $lateReader[0..1]
    '[Rejoin] PASS host pickup owner=200 id=36 epoch=3 content=213773794 magazine=20441765 part=13114382'
    $lateReader[2..3]
)

$extractWriter = $guestLines + '[Rejoin] original pistol token=6 content=213773794 seed=771 chamber=3029506943'
$extractHost = @(
    $hostLines
    "[BuyerDraw] PASS drawn owner=100 seed=-42 id=36 epoch=2 fingerprint=$hash"
    "[BuyerDraw] PASS released owner=0 seed=-42 id=36 epoch=3 fingerprint=$hash"
    '[Tube] Shared pack 36 stored=True'
    '[Tube] PASS locked guest stash left extraction uncommitted.'
    '[Tube] PASS guest stash saved after retry.'
    '[Orders] PASS guest tube and extraction objectives parts=3'
    '[Tube] PASS reopened guest pistol id=36 parts=3'
    '[Tube] PASS extracted purchase id=36 seed=-42 container=unchanged'
    '[Tube] PASS private extraction id=36 added=0'
)
$extractReader = @(
    '[BuyerDraw] PASS pocket id=36 epoch=2'
    '[BuyerDraw] PASS drawn id=36 epoch=2'
    '[BuyerDraw] PASS released id=36 epoch=3'
    '[Tube] Stored guest pack 36'
    '[Tube] PASS saved pistol id=36 parts=3'
    '[Tube] PASS private extraction id=36 added=1'
)
$interruptHost = $extractHost[0..17] + '[Tube] PASS committed before acknowledgement id=36 seed=-42'
$interruptReader = $extractReader[0..3] + '[Tube] PASS interrupted before acknowledgement id=36'
$journal = '[Tube] PASS journaled extraction before replacement id=36 seed=-42'
$pendingHost = $extractHost[0..14] + $journal + $interruptHost[-1]
$savedObjectives = '[Orders] PASS saved guest objectives tube=3 extraction=3'
$armedOrder = '[Orders] PASS armed guest order firearms=0/3'
$savedOrder = '[Orders] PASS saved guest order firearms=1/3'
$script:rejected = 0
function Test-ParkedEvidence {
    param([string]$Reject, [string[]]$Server=$hostLines, [string[]]$Writer=$guestLines,
        [string[]]$Reader=@("$info [Rejoin] PASS live facility tracking resumed."), [switch]$Late, [switch]$HostPickup,
        [switch]$DelayConfirmation, [switch]$TradeExtract, [switch]$InterruptExtract, [switch]$PendingExtraction,[switch]$CheckObjectives,[switch]$ArmsOrder, [string]$InvalidMarker,
        [string]$Private=$privateDrop, [int]$OmitPlugin=-1, [int]$BadSummary=-1,
        [switch]$Crash, [switch]$WrongLog, [switch]$Overlap, [switch]$ExpiredHost, [switch]$StaleSummary)
    if ($TradeExtract) {
        if ($InterruptExtract) {
            if (!$PSBoundParameters.ContainsKey('Server')) {
                $Server = if ($PendingExtraction) { $pendingHost } else { $interruptHost }
            }
            if (!$PSBoundParameters.ContainsKey('Reader')) { $Reader = $interruptReader }
        }
        elseif (!$PSBoundParameters.ContainsKey('Server')) { $Server = $extractHost }
        if (!$PSBoundParameters.ContainsKey('Writer')) { $Writer = $extractWriter }
        if (!$InterruptExtract -and !$PSBoundParameters.ContainsKey('Reader')) { $Reader = $extractReader }
    } elseif ($HostPickup) {
        if (!$PSBoundParameters.ContainsKey('Server')) { $Server = $pickupHost }
        if (!$PSBoundParameters.ContainsKey('Reader')) { $Reader = $pickupReader }
        if (!$PSBoundParameters.ContainsKey('Writer')) { $Writer = $lateWriter }
    } elseif ($Late) {
        if (!$PSBoundParameters.ContainsKey('Server')) { $Server = $lateHost }
        if (!$PSBoundParameters.ContainsKey('Writer')) { $Writer = $lateWriter }
        if (!$PSBoundParameters.ContainsKey('Reader')) { $Reader = $lateReader }
    }
    if ($TradeExtract) { $Server = @($Server) + '[Orders] Full payout players=2 items=0 money=0 XP=25' }
    $samples = $Server,$Writer,$Reader
    $paths = foreach ($i in 0..2) {
        $file = Join-Path $folder "player_$i.log"
        $lines = @(
            if ($i -ne $OmitPlugin) { '[Info   :   BepInEx] Loading [Multiplayer by LionManOfGod 0.1.0]' }
            $samples[$i]
            if (!$i -and $Late -and $Private) { $Private }
            '[PortTest] gap coverage final: fixture'
        )
        Set-Content -LiteralPath $file -Value $lines
        $report = @($file,'exceptions: 0 (0 distinct)','no crash')
        if ($i -eq $BadSummary) { $report[1] = 'exceptions: 1 (1 distinct)' }
        if ($i -eq 2 -and $Crash) { $report[2] = 'crash' }
        if ($i -eq 1 -and $WrongLog) { $report[0] = 'another.log' }
        Set-Content -LiteralPath "$file.summary.txt" -Value $report
        $file
    }
    $start = [IO.File]::GetCreationTimeUtc($paths[2])
    $hostEnd = if ($ExpiredHost) { $start } else { $start.AddSeconds(5) }
    $closed = if ($Overlap) { $start } elseif ($StaleSummary) { $start.AddSeconds(-5) } else { $start.AddSeconds(-2) }
    [IO.File]::SetLastWriteTimeUtc($paths[0],$hostEnd)
    [IO.File]::SetLastWriteTimeUtc($paths[1],$start.AddSeconds(-4))
    [IO.File]::SetLastWriteTimeUtc("$($paths[1]).summary.txt",$closed)
    if ($InterruptExtract) {
        $markers = Join-Path $folder "build/lab/interrupt-$profileId"
        $null = New-Item -ItemType Directory -Path $markers -Force
        [IO.File]::SetLastWriteTimeUtc($paths[2],$start.AddSeconds(7))
        foreach ($step in 'committed','stopped') {
            $path = Join-Path $markers $step
            $value = if ($InvalidMarker -eq $step) { [guid]::Empty.ToString('D') } else { $profileId.ToString('D') }
            [IO.File]::WriteAllText($path,$value,[Text.Encoding]::ASCII)
            $when = if ($step -eq 'committed') { 4 } else { 6 }
            if ($InvalidMarker -eq 'stale' -and $step -eq 'committed') { $when = -1 }
            if ($InvalidMarker -eq 'reversed' -and $step -eq 'stopped') { $when = 3 }
            if ($InvalidMarker -eq 'late' -and $step -eq 'stopped') { $when = 8 }
            [IO.File]::SetLastWriteTimeUtc($path,$start.AddSeconds($when))
        }
    }
    $logs = foreach ($file in $paths) { Get-Item -LiteralPath $file }
    $handoff = @{}
    try { $result = @(& $proof -Logs $logs -Late:$Late -HostPickup:$HostPickup -DelayConfirmation:$DelayConfirmation -TradeExtract:$TradeExtract -InterruptExtract:$InterruptExtract -PendingExtraction:$PendingExtraction -CheckObjectives:$CheckObjectives -ArmsOrder:$ArmsOrder -TradeResult $handoff 6>&1) }
    catch {
        if (!$Reject -or !$_.Exception.Message.StartsWith($Reject)) { throw }
        if ($handoff.Count) { throw 'Rejected evidence supplied a reopen profile.' }
        $script:rejected++
        return
    }
    if ($Reject) { throw "Accepted corrupt evidence, expected $Reject" }
    if ($TradeExtract) {
        if ($handoff.TutorialRecipients -ne 0 -or $handoff.Count -ne (3 + [int]$PendingExtraction.IsPresent + [int]$CheckObjectives.IsPresent + [int]$ArmsOrder.IsPresent) -or
            $handoff.ContainsKey('ArmsOrder') -ne $ArmsOrder.IsPresent -or
            ($ArmsOrder -and ($handoff.ArmsOrder -isnot [bool] -or !$handoff.ArmsOrder)) -or
            $handoff.ContainsKey('CheckObjectives') -ne $CheckObjectives.IsPresent -or
            ($CheckObjectives -and ($handoff.CheckObjectives -isnot [bool] -or !$handoff.CheckObjectives)) -or
            $handoff.ContainsKey('PendingExtraction') -ne $PendingExtraction.IsPresent -or
            ($PendingExtraction -and ($handoff.PendingExtraction -isnot [bool] -or !$handoff.PendingExtraction)) -or
            $handoff.Profile -isnot [guid] -or $handoff.Profile -ne $profileId -or
            $handoff.TradeSeed -isnot [int] -or $handoff.TradeSeed -ne -42) {
            throw 'Wrong profile or signed purchase seed for ReopenTrade.'
        }
        $suffix = if ($CheckObjectives) { ' -CheckObjectives' } elseif ($PendingExtraction) { ' -PendingExtraction' } elseif ($ArmsOrder) { ' -ArmsOrder' } else { '' }
        $commands = @($result -cmatch '^Reopen twice with ')
        if ($commands.Count -ne 1 -or [string]$commands[0] -cne "Reopen twice with ./tests/ReopenTrade.ps1 -Profile $profileId -TradeSeed -42$suffix -TutorialRecipients 0") {
            throw 'Wrong reopen command or switches.'
        }
    } elseif ($handoff.Count) { throw 'Unexpected reopen profile without extraction.' }
    if (@($result -ceq "Checked $profileId extract=$($TradeExtract.IsPresent) pending=$($PendingExtraction.IsPresent)").Count -ne 1 -or
        @($result -cmatch '^PASS traded pistol seed=-42 ').Count -ne 1) {
        throw 'Missing successful proof or incorrect original account profile.'
    }
}

$null = New-Item -ItemType Directory -Path $folder
try {
    Set-Content -LiteralPath $proof -Value @('param($Logs,[switch]$Late,[switch]$HostPickup,[switch]$DelayConfirmation,[switch]$TradeExtract,[switch]$InterruptExtract,[switch]$PendingExtraction,[switch]$CheckObjectives,[switch]$ArmsOrder,[hashtable]$TradeResult)',
        '$project = $PSScriptRoot', $definitions[0].Extent.Text, 'Assert-ParkedTrade @PSBoundParameters')
    # Account contents are covered separately. Check dispatch without reading any real profile.
    Set-Content -LiteralPath "$folder/VerifyRestartAccounts.ps1" -Value @'
[CmdletBinding()]
param([guid]$Profile,[int]$TutorialRecipients,[switch]$TradePark,[switch]$TradeExtract,[int]$TradeSeed,[switch]$PendingExtraction)
if (!$TradePark) { throw 'Wrong account verifier mode.' }
if ($TradeExtract -and $TradeSeed -ne -42) { throw 'Wrong purchase seed.' }
if (!$TradeExtract -and $PSBoundParameters.ContainsKey('TradeSeed')) { throw 'Unexpected purchase seed.' }
"Checked $Profile extract=$($TradeExtract.IsPresent) pending=$($PendingExtraction.IsPresent)"
'@
    Test-ParkedEvidence
    $wait = '[Rejoin] PASS native pocket waiting ms=1600'
    $delayed = $hostLines[0..10] + $wait + $hostLines[-1]
    Test-ParkedEvidence -DelayConfirmation -Server $delayed
    Test-ParkedEvidence -DelayConfirmation -Server ($delayed -replace 'ms=1600','ms=14999')
    $unexpectedWait = 'Unexpected, missing or repeated native pocket wait'
    Test-ParkedEvidence $unexpectedWait -DelayConfirmation
    Test-ParkedEvidence $unexpectedWait -Server $delayed
    Test-ParkedEvidence $unexpectedWait -Late -Server ($lateHost + $wait)
    Test-ParkedEvidence $unexpectedWait -DelayConfirmation -Server ($delayed + $wait)
    Test-ParkedEvidence $unexpectedWait -DelayConfirmation -Server $delayed -Writer ($guestLines + $wait)
    Test-ParkedEvidence $unexpectedWait -DelayConfirmation -Server $delayed -Reader @($wait)
    $badWait = 'Invalid native pocket wait'
    Test-ParkedEvidence $badWait -DelayConfirmation -Server ($hostLines[0..9] + $wait + $hostLines[10,11])
    Test-ParkedEvidence $badWait -DelayConfirmation -Server ($hostLines + $wait)
    Test-ParkedEvidence $badWait -DelayConfirmation -Server ($delayed -notmatch 'fresh process')
    Test-ParkedEvidence $badWait -DelayConfirmation -Server ($delayed + $hostLines[10])
    Test-ParkedEvidence $badWait -DelayConfirmation -Server ($hostLines[0..10] + "$info $wait" + $hostLines[-1])
    foreach ($invalidMs in '1599','15000','-1600','1600x','1600 ms') {
        Test-ParkedEvidence $badWait -DelayConfirmation -Server ($delayed -replace 'ms=1600',"ms=$invalidMs")
    }
    $sale = 'Invalid sale, lock, withdrawal or grip sequence'
    Test-ParkedEvidence $sale -Server ($hostLines -notmatch 'locked withdrawal')
    Test-ParkedEvidence $sale -Server ($hostLines -replace 'retry id=7','retry id=8')
    Test-ParkedEvidence $sale -Writer ($guestLines -notmatch 'preview')
    Test-ParkedEvidence $sale -Writer ($guestLines -replace 'grip id=7','grip id=9')
    Test-ParkedEvidence $sale -Writer ($guestLines -replace 'id=36 epoch=2','id=36 epoch=1')
    Test-ParkedEvidence 'Missing or repeated' -Server ($hostLines -notmatch 'PASS parked ')
    Test-ParkedEvidence 'Missing or repeated' -Server ($hostLines + $hostLines[-1])
    Test-ParkedEvidence 'Invalid traded weapon evidence' -Server ($hostLines -replace 'PASS parked ','PASS returned ')
    Test-ParkedEvidence 'Traded pistol changed' -Server ($hostLines -replace 'parked owner=100','parked owner=101')
    Test-ParkedEvidence 'Traded pistol changed' -Server ($hostLines -replace 'returned owner=100 seed=-42','returned owner=100 seed=-43')
    Test-ParkedEvidence 'Traded pistol changed' -Server ($hostLines[0..10] + $hostLines[-1].Replace($hash,('F' * 64)))
    Test-ParkedEvidence 'Traded pistol lost' -Server ($hostLines -replace 'id=36 epoch=2','id=37 epoch=2')
    Test-ParkedEvidence 'Traded pistol lost' -Server ($hostLines -replace 'id=36 epoch=2','id=36 epoch=1')
    Test-ParkedEvidence 'Guest did not carry' -Writer $guestLines[0,2,1,3]
    Test-ParkedEvidence 'Host did not restore' -Server ($hostLines[0..4] + $hostLines[6,5] + $hostLines[7..11])
    Test-ParkedEvidence 'Replacement guest repeated' -Reader $guestLines
    Test-ParkedEvidence 'Missing original host profile' -Server ($hostLines -notmatch 'user data folder')
    Test-ParkedEvidence -Late
    Test-ParkedEvidence 'Missing or repeated' -Server $lateHost
    Test-ParkedEvidence 'Missing or repeated' -Late -Server $hostLines
    Test-ParkedEvidence 'Missing or repeated' -Late -Server ($lateHost + $lateHost[10])
    Test-ParkedEvidence 'Invalid traded weapon evidence' -Late -Server ($lateHost -replace 'released owner=0','released owner=100')
    Test-ParkedEvidence 'Invalid traded weapon evidence' -Late -Server ($lateHost -replace 'returned owner=0','returned owner=100')
    Test-ParkedEvidence 'Traded pistol lost' -Late -Server ($lateHost -replace 'epoch=3','epoch=2')
    Test-ParkedEvidence 'Traded pistol lost' -Late -Server ($lateHost[0..11] + $lateHost[-1].Replace('epoch=3','epoch=4'))
    Test-ParkedEvidence 'Traded pistol lost' -Late -Server ($lateHost -replace 'id=36 epoch=3','id=17 epoch=3')
    Test-ParkedEvidence 'Traded pistol changed' -Late -Server ($lateHost[0..11] + $lateHost[-1].Replace($hash,('F' * 64)))
    Test-ParkedEvidence 'Missing late route' -Late -Server ($lateHost -replace '30000','29999')
    Test-ParkedEvidence 'Missing late route' -Late -Server ($lateHost -replace 'routes=1','routes=2')
    Test-ParkedEvidence 'Missing late route' -Late -Server ($lateHost[0..9] + $lateHost[11,10,12])
    Test-ParkedEvidence 'Late trade requires normal' -Late -Reader ($lateReader -replace 'count=0','count=1')
    Test-ParkedEvidence 'Late trade requires normal' -Late -Server ($lateHost + '[Disconnect] Restored personal M1911A1 seed=-42 chamber=13')
    Test-ParkedEvidence 'Late trade requires normal' -Late -Reader ($lateReader + "$info [Rejoin] Shortened four startup waits for the replacement guest.")
    Test-ParkedEvidence 'Late trade requires the original' -Late -Reader (@($lateWriter[0]) + $lateReader[1..3])
    $pistol = 'Expected one loaded private pistol'
    Test-ParkedEvidence $pistol -Late -Private ''
    Test-ParkedEvidence $pistol -Late -Private ($privateDrop -replace 'seed=771','seed=772')
    Test-ParkedEvidence $pistol -Late -Private ($privateDrop -replace 'rounds=3','rounds=2')
    Test-ParkedEvidence $pistol -Late -Server ($lateHost + $privateDrop)
    Test-ParkedEvidence $pistol -Late -Writer ($lateWriter -notmatch 'Sent personal pistol')
    $invalid = 'Unclean late trade log'
    foreach ($peer in 0..2) {
        Test-ParkedEvidence $invalid -Late -OmitPlugin $peer
        Test-ParkedEvidence $invalid -Late -BadSummary $peer
    }
    Test-ParkedEvidence $invalid -Late -Crash
    Test-ParkedEvidence $invalid -Late -WrongLog
    Test-ParkedEvidence $invalid -Late -Reader ($lateReader + '[Error  :Multiplayer by LionManOfGod] failed')
    Test-ParkedEvidence 'Late trade requires one live host' -Late -Overlap
    Test-ParkedEvidence 'Late trade requires one live host' -Late -ExpiredHost
    Test-ParkedEvidence 'Late trade requires one live host' -Late -StaleSummary
    Test-ParkedEvidence -Late -HostPickup
    Test-ParkedEvidence 'Host pickup requires late' -HostPickup
    Test-ParkedEvidence 'Missing or repeated' -Late -HostPickup -Server $lateHost
    Test-ParkedEvidence 'Missing or repeated' -Late -Server $pickupHost
    Test-ParkedEvidence 'Host pickup changed owner' -Late -HostPickup -Server ($pickupHost -replace 'taken owner=200','taken owner=100')
    Test-ParkedEvidence 'Host pickup changed owner' -Late -HostPickup -Server ($pickupHost -replace 'returned owner=200','returned owner=300')
    Test-ParkedEvidence 'Invalid traded weapon' -Late -HostPickup -Server ($pickupHost -replace 'taken owner=200','taken owner=0')
    Test-ParkedEvidence 'Traded pistol lost' -Late -HostPickup -Server ($pickupHost -replace 'taken owner=200 seed=-42 id=36 epoch=3','taken owner=200 seed=-42 id=36 epoch=4')
    Test-ParkedEvidence 'Expected host pickup' -Late -HostPickup -Server ($pickupHost[0..10] + $pickupHost[12,11,13,14])
    Test-ParkedEvidence $sale -Late -HostPickup -Server ($pickupHost -replace 'shots=0','shots=1')
    Test-ParkedEvidence $sale -Late -HostPickup -Server ($pickupHost -replace 'native host right','native host left')
    Test-ParkedEvidence $sale -Late -HostPickup -Server $pickupHost[0..13]
    Test-ParkedEvidence 'Unexpected, missing' -Late -Reader $pickupReader
    Test-ParkedEvidence 'Unexpected, missing' -Late -HostPickup -Reader $lateReader
    Test-ParkedEvidence 'Unexpected, missing' -Late -HostPickup -Reader ($pickupReader + $pickupReader[2])
    $unobserved = 'Guest did not confirm'
    Test-ParkedEvidence $unobserved -Late -HostPickup -Reader $pickupReader[0,2,1,3,4]
    foreach ($field in 'owner','id','epoch','content','magazine','part') {
        Test-ParkedEvidence $unobserved -Late -HostPickup -Reader ($pickupReader -replace "$field=\d+","$field=9")
    }
    Test-ParkedEvidence -TradeExtract
    $unexpected = 'Unexpected trade extraction'
    Test-ParkedEvidence $unexpected -Server $extractHost
    Test-ParkedEvidence $unexpected -Reader $extractReader
    Test-ParkedEvidence $unexpected -TradeExtract -Writer ($guestLines + $extractReader[0])
    $privateIdentity = 'Expected a private pistol distinct'
    Test-ParkedEvidence $privateIdentity -TradeExtract -Writer $guestLines
    Test-ParkedEvidence $privateIdentity -TradeExtract -Writer ($extractWriter + $extractWriter[-1])
    Test-ParkedEvidence $privateIdentity -TradeExtract -Writer ($extractWriter -replace 'seed=771','seed=-42')
    $invalidPurchase = 'Invalid purchased pistol'
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost[0..10] + $extractHost[12,11] + $extractHost[13..20])
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost[0..13] + $extractHost[15,14] + $extractHost[16..20])
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost[0..14] + $extractHost[16,15] + $extractHost[17..20])
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'stored=True','stored=False')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'added=0','added=1')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'drawn owner=100','drawn owner=200')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'released owner=0','released owner=100')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'id=36 epoch=3','id=36 epoch=2')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost[0..11] + $extractHost[12].Replace($hash,('A' * 64)) + $extractHost[13..20])
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'reopened guest pistol id=36','reopened guest pistol id=7')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'seed=-42 container','seed=42 container')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -replace 'container=unchanged','container=changed')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader $extractReader[1,0,2,3,4,5]
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader $extractReader[0,1,2,4,3,5]
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader -replace 'Stored guest pack 36','Stored guest pack 7')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader -replace 'added=1','added=0')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader -replace 'id=36','id=7')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader -replace 'epoch=3','epoch=2')
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader -replace 'parts=3','parts=1')
    foreach ($line in $extractHost[12..20]) {
        Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost -cne $line)
        Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost + $line)
    }
    foreach ($line in $extractReader) {
        Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader -cne $line)
        Test-ParkedEvidence $invalidPurchase -TradeExtract -Reader ($extractReader + $line)
    }
    $cut = @{ TradeExtract=$true; InterruptExtract=$true }
    Test-ParkedEvidence @cut
    Test-ParkedEvidence @cut -Server ($interruptHost[0..17] + '[PortTest] unrelated line' + $interruptHost[-1])
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server $interruptHost -Reader $interruptReader
    Test-ParkedEvidence $invalidPurchase @cut -Server $extractHost -Reader $extractReader
    Test-ParkedEvidence $invalidPurchase @cut -Server ($interruptHost -replace 'acknowledgement id=36 seed=-42','acknowledgement id=36 seed=42')
    Test-ParkedEvidence $invalidPurchase @cut -Server ($interruptHost -replace 'acknowledgement id=36','acknowledgement id=6')
    Test-ParkedEvidence $invalidPurchase @cut -Reader ($interruptReader -replace 'acknowledgement id=36','acknowledgement id=6')
    Test-ParkedEvidence $invalidPurchase @cut -Server ($interruptHost[0..16] + $interruptHost[18,17])
    Test-ParkedEvidence $invalidPurchase @cut -Reader $interruptReader[0,1,2,4,3]
    Test-ParkedEvidence $invalidPurchase @cut -Server $interruptHost[0..17]
    Test-ParkedEvidence $invalidPurchase @cut -Reader $interruptReader[0..3]
    foreach ($extra in @($interruptHost[-1]) + $extractHost[18..20]) {
        Test-ParkedEvidence $invalidPurchase @cut -Server ($interruptHost + $extra)
    }
    foreach ($extra in @($interruptReader[-1]) + $extractReader[4..5]) {
        Test-ParkedEvidence $invalidPurchase @cut -Reader ($interruptReader + $extra)
    }
    $finished = "$info [Rejoin] PASS live facility tracking resumed."
    Test-ParkedEvidence 'Interrupted extraction unexpectedly' @cut -Server ($interruptHost + $finished)
    Test-ParkedEvidence 'Interrupted extraction unexpectedly' @cut -Reader ($interruptReader + $finished)
    foreach ($fault in 'committed','stopped','stale','reversed','late') {
        Test-ParkedEvidence 'Stale or mismatched interruption' @cut -InvalidMarker $fault
    }
    $pending = @{ TradeExtract=$true; InterruptExtract=$true; PendingExtraction=$true }
    Test-ParkedEvidence @pending
    Test-ParkedEvidence @pending -Server ($pendingHost[0..15] + '[PortTest] unrelated line' + $pendingHost[-1])
    $badFlags = 'Pending extraction requires interruption.'
    Test-ParkedEvidence $badFlags -PendingExtraction
    Test-ParkedEvidence $badFlags -PendingExtraction -TradeExtract
    Test-ParkedEvidence $badFlags -PendingExtraction -InterruptExtract
    Test-ParkedEvidence $unexpected -Server ($hostLines + $journal)
    Test-ParkedEvidence $unexpected @pending -Writer ($guestLines + $journal)
    Test-ParkedEvidence $invalidPurchase -TradeExtract -Server ($extractHost + $journal)
    Test-ParkedEvidence $invalidPurchase @cut -Server $pendingHost
    Test-ParkedEvidence $invalidPurchase @pending -Server $interruptHost
    Test-ParkedEvidence $invalidPurchase @pending -Server ($pendingHost[0..14] + $pendingHost[16,15])
    Test-ParkedEvidence $invalidPurchase @pending -Server ($pendingHost -replace 'replacement id=36','replacement id=7')
    Test-ParkedEvidence $invalidPurchase @pending -Server ($pendingHost -replace 'replacement id=36 seed=-42','replacement id=36 seed=42')
    Test-ParkedEvidence $invalidPurchase @pending -Server ($pendingHost -cne $journal)
    Test-ParkedEvidence $invalidPurchase @pending -Server $pendingHost[0..15]
    Test-ParkedEvidence $invalidPurchase @pending -Reader ($interruptReader + $journal)
    Test-ParkedEvidence $invalidPurchase @pending -Reader $extractReader
    foreach ($extra in $pendingHost[15..16] + $extractHost[15..20]) {
        Test-ParkedEvidence $invalidPurchase @pending -Server ($pendingHost + $extra)
    }
    Test-ParkedEvidence 'Stale or mismatched interruption' @pending -InvalidMarker 'stopped'

    $invalidArms = 'Arms order requires extraction'
    $badStart = 'Invalid host Arms order'
    Test-ParkedEvidence $invalidArms -ArmsOrder
    Test-ParkedEvidence $invalidArms @pending -ArmsOrder
    Test-ParkedEvidence $invalidArms -TradeExtract -CheckObjectives -ArmsOrder
    Test-ParkedEvidence $badStart -Server ($hostLines + $armedOrder)
    Test-ParkedEvidence $unexpected -Server ($hostLines + $savedOrder)
    $invalidObjectives = 'Objective verification requires extraction'
    Test-ParkedEvidence $invalidObjectives -CheckObjectives
    Test-ParkedEvidence $invalidObjectives @pending -CheckObjectives
    Test-ParkedEvidence $unexpected -Server ($hostLines + $savedObjectives)
    Test-ParkedEvidence $invalidPurchase @pending -Server ($pendingHost + $savedObjectives)
    foreach ($interrupt in $false,$true) {
        $options = @{ TradeExtract=$true; InterruptExtract=$interrupt }
        $plain = if ($interrupt) { $interruptHost } else { $extractHost }
        $guest = if ($interrupt) { $interruptReader } else { $extractReader }
        $checked = $plain[0..16] + $savedObjectives + $plain[17..($plain.Count-1)]
        Test-ParkedEvidence @options -CheckObjectives -Server $checked
        Test-ParkedEvidence $invalidPurchase @options -Server $checked
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server $plain
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server ($checked + $savedObjectives)
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server ($checked -replace 'tube=3','tube=2')
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server ($checked -replace 'extraction=3','extraction=4')
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server ($plain[0..15] + $savedObjectives + $plain[16..($plain.Count-1)])
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server ($plain[0..17] + $savedObjectives + $plain[18..($plain.Count-1)])
        Test-ParkedEvidence $invalidPurchase @options -CheckObjectives -Server $checked -Reader ($guest + $savedObjectives)
        Test-ParkedEvidence $unexpected @options -CheckObjectives -Server $checked -Writer ($extractWriter + $savedObjectives)

        $armed = @($plain[0],$armedOrder) + $plain[1..16] + $savedOrder + $plain[17..($plain.Count-1)]
        Test-ParkedEvidence @options -ArmsOrder -Server $armed
        Test-ParkedEvidence $badStart @options -Server $armed
        Test-ParkedEvidence $badStart @options -ArmsOrder -Server ($armed -cne $armedOrder)
        Test-ParkedEvidence $badStart @options -ArmsOrder -Server ($armed + $armedOrder)
        Test-ParkedEvidence $badStart @options -ArmsOrder -Server ($armed -replace 'firearms=0/3','firearms=1/3')
        Test-ParkedEvidence $badStart @options -ArmsOrder -Server ($armed[0,2,3,1] + $armed[4..($armed.Count-1)])
        Test-ParkedEvidence $badStart @options -ArmsOrder -Server $armed -Writer ($extractWriter + $armedOrder)
        Test-ParkedEvidence $badStart @options -ArmsOrder -Server $armed -Reader ($guest + $armedOrder)
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server ($armed -cne $savedOrder)
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server ($armed + $savedOrder)
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server ($armed -replace 'firearms=1/3','firearms=2/3')
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server ($armed[0..16] + $armed[18,17] + $armed[19..($armed.Count-1)])
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server ($armed[0..17] + $armed[19,18] + $armed[20..($armed.Count-1)])
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server ($armed + $savedObjectives)
        Test-ParkedEvidence $invalidPurchase @options -ArmsOrder -Server $armed -Reader ($guest + $savedOrder)
        Test-ParkedEvidence $unexpected @options -ArmsOrder -Server $armed -Writer ($extractWriter + $savedOrder)
    }
    Write-Host "PASS early, delayed, late, host pickup, extraction, interrupted, pending extraction and synthetic and Arms order checkpoint evidence and rejection of $script:rejected invalid archives."
} finally {
    $resolved = (Resolve-Path -LiteralPath $folder).ProviderPath
    if ($resolved -ne [IO.Path]::GetFullPath($folder) -or (Split-Path -Leaf $resolved) -notmatch '^RetubedTrade-[0-9a-f]{32}$') {
        throw 'Unexpected temporary trade archive path.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
