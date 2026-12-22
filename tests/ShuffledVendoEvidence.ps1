# Exercise the launchers and real stock verifier without accessing a game or user data.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$leaf = 'vendo-' + [guid]::NewGuid().ToString('N')
$root = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $leaf)).FullName
$prior = @{}
foreach ($key in 'RETUBED_ROOT','RETUBED_COOP_TRIAL_VENDO_STOCK','RETUBED_COOP_TRIAL_VENDO_REPLACEMENT',
    'RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_REJOIN','RETUBED_COOP_PURCHASE_LAB','RETUBED_COOP_TRADE_INTERRUPT') {
    $prior[$key] = [Environment]::GetEnvironmentVariable($key)
}

function Write-VendoFixture([guid]$Fresh) {
    if ($Fresh -eq [guid]::Empty -or !$seen.Add($Fresh)) { throw 'Reused session.' }
    $trace.Add('launch')
    $fixture.Session = $Fresh
    $stamp = [datetime]::new(2026,12,22,0,0,0,[DateTimeKind]::Utc)
    foreach ($side in 'Host','Guest') {
        $offset = $seen.Count * 2 + [int]($side -eq 'Guest')
        $filename = 'player_' + $stamp.AddSeconds($offset).ToString('yyyyMMdd_HHmmss',[cultureinfo]::InvariantCulture) + '.log'
        $fixture[$side] = $filename
        $dir = [IO.Directory]::CreateDirectory("$fake/build/lab/Pair$side/logs").FullName
        $file = Join-Path $dir $filename
        $folder = [IO.Directory]::CreateDirectory("$fake/build/lab/Pair$side/profiles/$Fresh").FullName
        $prefix = "[FieldVendos] role=$side stage=0"
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $folder"
            if ($expectsReplacement) { '[Campaign] Facility Shuffle order=2,0,1,4,3,5' }
            '[Facility] Beginning level generation of extref://footlong.base/FLevel_Bunker3_Warehouses and seed 999918198. Weather is extref://footlong.base/FacilityWeather/FW_Chill'
            "[Campaign] Generated seed=$expectedSeed level=extref://footlong.base/FLevel_Bunker3_Warehouses rooms=36 layout=A9F1DE63"
            "$prefix station=0 id=10D64F85 port=0 locked=False seated=True chip=CHIP seed=0 broken=False xpOverlap=0 stock=[grenade] apps=[]"
            "$prefix station=1 id=67202207 port=0 locked=False seated=True chip=CHIP seed=0 broken=False xpOverlap=0 stock=[other] apps=[]"
            "$prefix station=1 id=67202207 port=1 locked=False seated=False chip=empty"
            "$prefix stations=2 unique=2 ports=3 chips=2 entries=2 unsupported=0"
            if ($side -eq 'Guest') {
                if ($expectsReplacement) { '[FieldVendos] Signaled guest insertion station=67202207 port=1 protected=0 items=1' }
                '[FieldVendos] Cleared guest stock station=10D64F85 port=0 items=1'
                if ($expectsReplacement) { '[FieldVendos] PASS suppressed guest repair station=67202207 port=0 items=1' }
                '[FieldVendos] PASS restored guest stock station=10D64F85 port=0 items=1'
            }
            if ($fullRun) { '[Facility] Beginning level generation of extref://footlong.base/FLevel_Bunker1_UpperReach and seed 1893237392. Weather is extref:///' }
        )
        $report = @($file,'exceptions: 0 (0 distinct)','no crash')
        if ($side -eq 'Guest') {
            if ($issue -eq 'none') { continue }
            switch ($issue) {
                'profile' { $lines[0] += '-other' }
                'role' { $lines[0] = $lines[0].Replace('PairGuest','PairHost') }
                'summary' { $report[0] += '-other' }
                'exception' { $report[1] = 'exceptions: 1 (1 distinct)' }
                'shuffle' { $lines[1] = '[Campaign] Facility Shuffle order=1,2,3,4,0,5' }
                'layout' { $lines = $lines -creplace 'A9F1DE63','ABCD1234' }
                'missing' { $lines = $lines -cnotmatch 'PASS suppressed' }
                'extra' { $lines += $lines[-2] }
                'late' { $lines[-1],$lines[-2] = $lines[-2],$lines[-1] }
                'swapped' { $lines[-4],$lines[-5] = $lines[-5],$lines[-4] }
                'port' { $lines[-2] = $lines[-2].Replace('port=0','port=2') }
                'same' { $lines = $lines -creplace 'station=67202207','station=10D64F85' }
                'noBoundary' { $lines = $lines -cnotmatch 'Bunker1_UpperReach' }
                'skippedStage' { $lines = $lines -creplace 'Bunker1_UpperReach','Bunker2_Offices' }
                'guestCounts' { $lines = $lines -creplace 'entries=2','entries=3' }
                'guestStock' { $lines = $lines -creplace 'stock=\[grenade\]','stock=[changed]' }
                'guestRetired' { $lines = $lines -creplace 'stock=\[other\]','stock=[changed]' }
                'guestEmpty' { $lines = $lines -creplace 'seated=False chip=empty','seated=True chip=CHIP' }
                'guestDuplicate' { $lines = @($lines[0..4]; $lines[4]; $lines[5..($lines.Length-1)]) }
                'guestLate' { $lines = @($lines[0..3]; $lines[5..7]; $lines[4]; $lines[8..($lines.Length-1)]) }
                'ambiguous' { [IO.File]::WriteAllText("$dir/player_20261222_010000.log",'another process') }
            }
        } else {
            switch ($issue) {
                'stock' { $lines = $lines -creplace 'stock=\[grenade\]','stock=[a,b]' }
                'retired' { $lines = $lines -creplace 'stock=\[other\]','stock=[]' }
                'missingEmpty' { $lines = $lines -cnotmatch 'chip=empty' }
                'unsupported' { $lines = $lines -creplace 'unsupported=0','unsupported=1' }
                'hostMutation' { $lines += '[FieldVendos] Cleared guest stock station=10D64F85 port=0 items=1' }
            }
        }
        if ($fullRun) {
            $lines += "[Campaign] Generated seed=$expectedSeed level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=14 layout=AC02A04F"
            if ($issue -eq 'afterGeneration') { $lines[-1],$lines[-2] = $lines[-2],$lines[-1] }
        }
        [IO.File]::WriteAllLines($file,[string[]]$lines)
        [IO.File]::WriteAllLines("$file.summary.txt",[string[]]$report)
        # Old logs can be newer than the files from this invocation.
        [IO.File]::SetLastWriteTimeUtc($file,$stamp.AddSeconds(-$offset))
    }
}

function Test-VendoRun([string]$issue,[string]$errorPrefix) {
    $fullRun = $issue -notin 'focused','simple'
    $expectsReplacement = $issue -ne 'simple'
    $expectedSeed = if ($expectsReplacement) { 313005737 } else { -2000510018 }
    $fixture = @{}
    $trace = [Collections.Generic.List[string]]::new()
    $argsFull = @{ FacilityShuffle=$true; VendoReplacement=$true }
    if ($issue -eq 'auto') { $argsFull.AutoGrid = $true; $argsFull.Seed = 313005737 }
    if ($issue -eq 'resume') { $argsFull.ResumeFixture = [guid]::NewGuid() }
    if ($issue -eq 'wrongSeed') { $argsFull.Seed = 1 }
    if ($issue -eq 'noShuffle') { $argsFull.FacilityShuffle = $false }
    $reason = $null
    try {
        $output = if ($fullRun) { & "$tests/FullCampaign.ps1" @argsFull 6>&1 }
                  else { & "$tests/VendoStock.ps1" -Replacement:$expectsReplacement 6>&1 }
    } catch { $reason = $_.Exception.Message }
    if ($errorPrefix) {
        if (!$reason -or !$reason.StartsWith($errorPrefix)) { throw "Unexpected $issue outcome ($reason)." }
    } elseif ($reason -or "$output" -notmatch 'PASS restored guest stock' -or
        ("$output" -match 'PASS suppressed guest repair') -ne $expectsReplacement -or
        ("$output" -match 'PASS shuffled victory and VendO replacement') -ne $fullRun) {
        throw "Missing $issue proof ($reason)."
    }
    $expected = if ($issue -in 'resume','wrongSeed','noShuffle') { '' }
                elseif (!$fullRun -or $issue -in 'none','ambiguous') { 'guard launch end' }
                else { 'guard launch end campaign' }
    if (($trace -join ' ') -cne $expected) { throw "Unexpected $issue order ($trace)." }
    [IO.File]::Open($dll,'Open','ReadWrite','None').Dispose()
    foreach ($key in $prior.Keys) {
        if ($key -ne 'RETUBED_ROOT' -and [Environment]::GetEnvironmentVariable($key) -cne 'inherited') {
            throw "Did not restore $key."
        }
    }
}

try {
    foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,'inherited') }
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    $fake = "$root/ModDev/Coop"
    $tests = [IO.Directory]::CreateDirectory("$fake/tests").FullName
    $scripts = [IO.Directory]::CreateDirectory("$fake/scripts").FullName
    $dll = Join-Path ([IO.Directory]::CreateDirectory("$fake/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dll,[byte[]](1,2,3))
    $seen = [Collections.Generic.HashSet[guid]]::new()
    foreach ($script in 'VendoStock','FullCampaign','VendoEvidence') {
        Copy-Item -LiteralPath "$PSScriptRoot/$script.ps1" -Destination $tests
    }
    Set-Content -LiteralPath "$tests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $root) { throw 'Expected synthetic install.' }
    'synthetic'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if ($Roots.Count -ne 1 -or $Roots[0] -ne 'synthetic') { throw 'Wrong solo roots.' }
    $trace.Add('guard')
    try { & $Action } finally { $trace.Add('end') }
}
'@
    Set-Content -LiteralPath "$scripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or $FacilityShuffle.IsPresent -ne $expectsReplacement -or
    $env:RETUBED_COOP_TRIAL_SEED -ne "$expectedSeed" -or $env:RETUBED_COOP_TRIAL_VENDO_STOCK -ne '1' -or
    $env:RETUBED_COOP_TRIAL_VENDO_REPLACEMENT -ne [int]$expectsReplacement -or
    (Test-Path Env:RETUBED_COOP_TRIAL_REJOIN) -or (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or
    (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) { throw 'Wrong VendO fixture settings.' }
if ($fullRun -and ($env:RETUBED_COOP_TRIAL_FULL -ne '1' -or $env:RETUBED_COOP_TRIAL_CHAIN -ne '1' -or
    $env:RETUBED_COOP_TRIAL_NEXT -ne '1' -or $env:RETUBED_COOP_TRIAL_AUTO_GRID -ne [int]($issue -eq 'auto'))) {
    throw 'Missing campaign settings.'
}
Write-VendoFixture $Session
'@
    Set-Content -LiteralPath "$tests/VerifyCampaign.ps1" -Value @'
[CmdletBinding()]
param([guid]$Session,[switch]$FacilityShuffle,[switch]$AutoGrid,[int]$First,[string[]]$FreshLogs)
$trace.Add('campaign')
if ($Session -ne $fixture.Session -or !$FacilityShuffle -or $First -ne 0 -or $AutoGrid.IsPresent -ne ($issue -eq 'auto') -or
    ($FreshLogs -join ',') -cne "$($fixture.Host),$($fixture.Guest)") { throw 'Wrong campaign verification arguments.' }
if ($issue -eq 'failedCampaign') { throw 'Synthetic campaign rejected.' }
'@
    foreach ($mode in 'simple','focused','combined','auto') { Test-VendoRun $mode }
    foreach ($mode in 'resume','wrongSeed','noShuffle') { Test-VendoRun $mode 'Use -VendoReplacement' }
    foreach ($mode in 'none','ambiguous') { Test-VendoRun $mode 'Expected one fresh VendO' }
    Test-VendoRun failedCampaign 'Synthetic campaign rejected.'
    foreach ($mode in 'profile','role','summary','exception') { Test-VendoRun $mode 'Invalid VendO profile' }
    Test-VendoRun shuffle 'Invalid VendO opening route'
    Test-VendoRun layout 'Different VendO opening layouts'
    Test-VendoRun missing 'Unexpected VendO trial markers'
    Test-VendoRun extra 'Unexpected VendO trial markers'
    Test-VendoRun hostMutation 'Unexpected VendO trial markers'
    Test-VendoRun late 'Expected exactly one guest-only'
    Test-VendoRun swapped 'Unexpected order of guest'
    Test-VendoRun port 'The repaired station'
    Test-VendoRun same 'The retired station'
    foreach ($mode in 'noBoundary','skippedStage','afterGeneration') { Test-VendoRun $mode 'Invalid VendO opening stage boundary' }
    Test-VendoRun guestCounts 'Different stage-zero VendO counts'
    foreach ($mode in 'guestStock','guestRetired') { Test-VendoRun $mode 'Different initial VendO items' }
    Test-VendoRun guestEmpty 'Expected empty VendO socket for Guest'
    foreach ($mode in 'guestDuplicate','guestLate') { Test-VendoRun $mode 'Missing unique pre-trial VendO socket for Guest' }
    Test-VendoRun stock 'Invalid stocked VendO socket for Host'
    Test-VendoRun retired 'Invalid stocked VendO socket for Host'
    Test-VendoRun missingEmpty 'Missing unique pre-trial VendO socket for Host'
    Test-VendoRun unsupported 'Invalid stage-zero VendO'
    Write-Host 'PASS paired VendO evidence, shared campaign logs, startup isolation and rejection cases.'
} finally {
    foreach ($key in $prior.Keys) {
        if ($null -eq $prior[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    }
    $target = Get-Item -LiteralPath $root
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $leaf -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid VendO fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
