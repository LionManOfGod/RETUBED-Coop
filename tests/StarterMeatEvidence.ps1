# Run the wrapper in a disposable install with no game, user files or native plugin.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'starter-evidence-' + [guid]::NewGuid().ToString('N')
$fixtureRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$keep = @{}
$settings = 'RETUBED_ROOT','RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB',
    'RETUBED_COOP_TRIAL_RESCUE_ROOM','RETUBED_COOP_TRIAL_SEED','RETUBED_COOP_TRIAL_STARTER_ROOM','RETUBED_COOP_TRIAL_HUB_SHOPS'
foreach ($key in $settings) { $keep[$key] = [Environment]::GetEnvironmentVariable($key) }
$seen = [Collections.Generic.HashSet[guid]]::new()

function New-ShopInventory([guid]$Session,[string]$Side) {
    $prefix = "[HubShops] role=$Side"
    $count = if ($Side -eq 'Host') { 4 } else { 3 }
    $offset = if ($Side -eq 'Host') { 300 } else { 500 }
    $actor = if ($Side -eq 'Host') { '-88' } else { 'none' }
    $defs = 'Store_Starter','StoreHub_1_PocketMeat','StoreHub_2_FashionMeat','StoreHub_3_HoardingMeat','StoreHub_4_FestiveMeat'
    $rows = @(
        "$prefix session=$Session scene=-$offset stores=5 defs=5 tills=10 boxes=$count spawners=5 flagsLoaded=True"
        foreach ($i in 0..4) {
            $flag = if ($i -eq 4) { 'none raw=none initial=none' } else {
                $npc = if (!$i) { 'StarterMeat' } else { $defs[$i].Split('_')[-1] }
                "extref://footlong.base/FacilityFlag/FoundMerchant_$($i)_$npc raw=absent initial=1"
            }
            "$prefix def=extref://footlong.base/Store/$($defs[$i]) instances=1 flag=$flag"
        }
        foreach ($i in 0..4) {
            $active = $i -eq 4
            $boxes = if ($active) { $count } else { 0 }
            $live = if ($active) { $actor } else { 'none' }
            "$prefix store=$($offset+$i) def=extref://footlong.base/Store/$($defs[$i]) self=$active hierarchy=$active enabled=True reset=$(!$active) merchant=$($offset+5+$i) identity=npc$i actor=$live listed=$boxes bound=$boxes tills=2"
        }
        foreach ($i in 4..0) {
            $active = $i -eq 4
            $live = if ($active) { $actor } else { 'none' }
            "$prefix spawner=$($offset+5+$i) identity=npc$i parent=$($offset+$i) self=True hierarchy=$active enabled=True registered=True actor=$live actorActive=$($live -ne 'none')"
        }
        foreach ($i in 0..9) {
            $store = $offset+($i%5)
            $type = if ($i -lt 5) { 'Static' } else { 'Handheld' }
            "$prefix till=$($offset+10+$i) type=$type store=$store parent=$store self=True hierarchy=False enabled=True"
        }
        foreach ($i in 1..$count) {
            "$prefix box=-$($offset+$i) store=$($offset+4) parent=none self=True hierarchy=True enabled=True product=extref://footlong.base/Product_$($Side)_$i quantity=1 purchasable=True purchased=False"
        }
        "$prefix inventory complete"
    )
    if ($Side -eq $faultRole) {
        switch ($problem) {
            'probeNone' { return }
            'probeStale' { $rows[0] = $rows[0].Replace("$Session",[guid]::NewGuid().ToString()) }
            'probeOther' { $rows[3] = $rows[3].Replace("role=$Side",'role=Other') }
            'probeCount' { $rows[0] = $rows[0].Replace("boxes=$count",'boxes=99') }
            'probeMissing' { $rows = $rows -cne $rows[7] }
            'probeDuplicate' { $rows[-2] = $rows[-3] }
            'probeWrongDef' { $rows[6] = $rows[6].Replace('Store_Starter','StoreHub_1_PocketMeat') }
            'probeWrongFlag' { $rows[1] = $rows[1].Replace('raw=absent','raw=2') }
            'probeTruncated' { $rows = $rows -cne $rows[-1] }
            'probeTwice' { $rows += $rows }
        }
    }
    $rows
}

function Write-StarterFixture([guid]$Fresh,[string]$Direction) {
    if (!$seen.Add($Fresh) -or $Fresh -eq [guid]::Empty) { throw 'Reused Starter Meat profile.' }
    $steps.Add($Direction)
    if ($Direction -eq 'release') { $fixture.Id = $Fresh.ToString('D') }
    $enabled = $Direction -cin 'guest','release'
    $effective = if ($enabled) { 1 } else { 2 }
    $placement = if ($enabled) { 'rooms=1 locks=2 position=-4,3,0,2' } else { 'rooms=0 locks=0 position=none' }
    $level = 'extref://footlong.base/FLevel_Bunker1_UpperReach'
    $hash = if ($enabled -or $problem -eq 'identical') { 'A494C8EC' } else { '705BC31F' }
    foreach ($side in 'Host','Guest') {
        $folder = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/profiles/$Fresh").FullName
        $logs = [IO.Directory]::CreateDirectory("$fakeProject/build/lab/Pair$side/logs").FullName
        $stamp = [datetime]::new(2026,12,22,0,0,0,[DateTimeKind]::Utc).AddSeconds($seen.Count)
        $path = Join-Path $logs ('player_' + $stamp.ToString('yyyyMMdd_HHmmss',[cultureinfo]::InvariantCulture) + '.log')
        $flag = if ($side -eq $Direction) { 2 } else { 1 }
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $folder"
            '[Info   :   BepInEx] Loading [Facility Shuffle 1.12.0]'
            '[Info   :Facility Shuffle] Facility Shuffle ready.'
            if (($shops -or $problem -eq 'probeDisabled') -and $problem -ne 'probeLate') { New-ShopInventory $Fresh $side }
            "[Starter] Hub role=$side local=$flag"
            if ($problem -eq 'probeLate') { New-ShopInventory $Fresh $side }
            if ($side -eq 'Guest') { '[Campaign] Applying host route 1073741825' }
            '[Info   :Facility Shuffle] Seed -2000510018: Upper Reach -> Habs -> Stilts -> Warehouses -> Offices -> Bridge'
            '[Campaign] Facility Shuffle order=0,3,4,2,1,5'
            "[Facility] Beginning level generation of $level and seed 1662047190. Weather is extref:///"
            "[Starter] Layout role=$side local=$flag eligible=$enabled effective=$effective"
            if ($enabled) { 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat' }
            "[Starter] Generated role=$side local=$flag $placement"
            "[Campaign] Generated seed=-2000510018 level=$level rooms=14 layout=$hash"
        )
        if ($Direction -ceq 'release') {
            $release = @(
                '[Campaign] PASS locked press rejected and unlocked door=7'
                '[CardTrial] Trying SecCard_L0 on SecLock_L0'
                '[CardTrial] reader=2 target=(1, 2, 3) pickup=(2, 3, 4) min=(3, 4, 5) max=(4, 5, 6)'
                '[Release] Ready door=12 reader=2 local=1'
            )
            if ($side -ceq 'Host') {
                $release += '[CardTrial] PASS downed guest blocked with valid held card'
                $release += '[Release] Downed door=12 reader=2 card=39 locked=True local=1'
                if ($problem -eq 'unlocked') { $release[-1] = $release[-1].Replace('locked=True','locked=False') }
                if ($problem -eq 'downedId') { $release[-1] = $release[-1].Replace('card=39','card=38') }
                $final = 2
                $key = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
                $progress = 2
                if ($problem -eq 'wrongFlag') { $progress = 1 }
                if ($problem -eq 'stringFlag') { $progress = '2' }
                if ($problem -eq 'otherFlag') { $key += '-other' }
                if ($problem -ne 'noCheckpoint') {
                    $slot = [IO.Directory]::CreateDirectory("$folder/coop/slot-1").FullName
                    $gzip = [IO.Compression.GZipStream]::new([IO.File]::Create("$slot/WorkOrders.json.gz"),[IO.Compression.CompressionMode]::Compress)
                    $writer = [IO.StreamWriter]::new($gzip)
                    $record = @{Version=0; Data=@{ CoopFlags=@{$key=$progress}; ObjectiveProgress=@{}
                        RunningWorkOrdersRefs=@(); TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@() }}
                    switch ($problem) {
                        'shopVersion' { $record.Version = '0' }
                        'shopExtra' { $record.Data.CoopFlags['extref://footlong.base/FacilityFlag/CannedMeat'] = 2 }
                        'shopOrders' { $record.Data.RunningWorkOrdersRefs = $null }
                        'shopReceipt' { $record.Data.CoopReceipts = @('pending') }
                    }
                    try { $writer.Write(($record | ConvertTo-Json -Depth 5 -Compress)) }
                    finally { $writer.Dispose() }
                }
            } else {
                $release += '[CardTrial] Holding 39'
                if ($problem -eq 'heldId') { $release[-1] = '[CardTrial] Holding 40' }
                $final = 1
            }
            $control = 0
            $release += @(
                '[CardTrial] PASS guest L0 keycard accepted once'
                '[Release] Accepted door=12 reader=2 card=39'
                "[Release] PASS door=12 reader=2 card=39 control=$control opens=1 local=$final"
            )
            switch ($problem) {
                'sameDoor' { $release = $release -creplace 'door=12','door=7' }
                'doorRange' { $release = $release -creplace 'door=12','door=200' }
                'readerRange' { $release = $release -creplace 'reader=2','reader=128' }
                'zeroCard' { $release = $release -creplace 'card=39','card=0' }
                'overflowCard' { $release = $release -creplace 'card=39','card=4294967296' }
                'controlRange' { $release = $release -creplace 'control=0','control=256' }
                'earlyRelease' { $release += $lines[-1]; $lines = $lines[0..($lines.Count-2)] }
            }
            if ($side -ceq 'Guest') {
                switch ($problem) {
                    'peerDoor' { $release = $release -creplace 'door=12','door=13' }
                    'peerReader' { $release = $release -creplace 'reader=2','reader=3' }
                    'peerControl' { $release = $release -creplace 'control=0','control=-1' }
                    'peerCard' { $release = $release -creplace '39','40' }
                    'writeGuest' { $release[-1] = $release[-1].Replace('local=1','local=2') }
                    'twoOpens' { $release[-1] = $release[-1].Replace('opens=1','opens=2') }
                    'changedCard' { $release[-1] = $release[-1].Replace('card=39','card=40') }
                    'wrongOrder' { $release[-3],$release[-2] = $release[-2],$release[-3] }
                    'wrongAsset' { $release[1] = $release[1].Replace('SecLock_L0','SecLock_L1') }
                    'wrongReader' { $release[2] = $release[2].Replace('reader=2','reader=1') }
                    'extra' { $release += '[Release] unexpected' }
                }
            } elseif ($problem -eq 'unchangedHost') { $release[-1] = $release[-1].Replace('local=2','local=1') }
            if ($problem -cmatch "^(omit|repeat)$side([0-8])$") {
                $mark = $release[[int]$Matches[2]]
                if ($Matches[1] -ceq 'omit') { $release = $release -cne $mark } else { $release += $mark }
            }
            $lines += $release
        } elseif ($problem -eq 'misplaced') { $lines += '[Release] Ready door=12 reader=2 local=1' }
        $report = @($path,'exceptions: 0 (0 distinct)','no crash')
        if ($problem -eq 'crossWeather' -and !$enabled) { $lines = $lines -creplace 'Weather is .*','Weather is other' }
        if ($side -eq $faultRole) {
            if ($problem -eq 'noLog') { continue }
            switch -Regex ($problem) {
                '^omit(\d+)$' { $lines = @($lines -cne $lines[[int]$Matches[1]]) }
                '^repeat(\d+)$' { $lines += $lines[[int]$Matches[1]] }
                '^profile$' { $lines[0] += '-stale' }
                '^plugin$' { $lines += '[Error  :Facility Shuffle] bad permutation' }
                '^version$' { $lines[1] = $lines[1].Replace('1.12.0','1.11.0') }
                '^role$' { $lines = $lines -creplace 'role=Guest','role=Host' }
                '^raw$' { $lines[-2] = $lines[-2].Replace('local=2','local=1') }
                '^route$' { $lines = $lines -creplace '1073741825','1073741827' }
                '^level$' { $lines = $lines -creplace 'UpperReach','InfectedReach' }
                '^seed$' { $lines = $lines -creplace '1662047190','12345' }
                '^order$' { $lines[-2],$lines[-3] = $lines[-3],$lines[-2] }
                '^eligible$' { $lines = $lines -creplace 'eligible=True','eligible=False' }
                '^effective$' { $lines = $lines -creplace 'effective=1','effective=2' }
                '^lock$' { $lines = $lines -creplace 'locks=2','locks=0' }
                '^position$' { $lines = $lines -creplace 'position=-4','position=4' }
                '^hidden$' { $lines[-2] = $lines[-2].Replace($placement,'rooms=1 locks=1 position=0,0,1,3') }
                '^nativeAfter$' { $lines[-3],$lines[-1] = $lines[-1],$lines[-3] }
                '^nativeBefore$' { $lines[-3],$lines[-4] = $lines[-4],$lines[-3] }
                '^extraNative$' { $lines += 'Room profile: extref://footlong.base/Room_Bunker_NPC_StarterMeat' }
                '^office$' { $lines += '[Office] Hub role=Guest fashion=2 pocket=1' }
                '^weather$' { $lines = $lines -creplace 'Weather is .*','Weather is other' }
                '^hash$' { $lines = $lines -creplace 'layout=A494C8EC','layout=AAAABBBB' }
                '^count$' { $lines = $lines -creplace 'rooms=14','rooms=13' }
                '^foreign$' { $lines += '[Rescue] Hub role=Guest local=2' }
                '^summary$' { $report[0] += '-stale' }
                '^exception$' { $report[1] = 'exceptions: 1 (1 distinct)' }
                '^crash$' { $report[2] = 'crash' }
            }
        }
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        if ($problem -ne 'noSummary') { [IO.File]::WriteAllLines("$path.summary.txt",[string[]]$report) }
    }
}

function Test-StarterWrapper([string]$problem,[string]$Only,[string]$faultRole='Guest',[switch]$shops) {
    $steps = [Collections.Generic.List[string]]::new()
    $options = @{}
    if ($Only) { $options.RescuedRole = $Only }
    if ($shops) { $options.InspectHubShops = $true }
    $branches = if ($Only) { $Only.ToLowerInvariant() } else { 'guest host' }
    $reason = $null
    $fixture = @{}
    # Keep earlier output even when a later guard fails.
    $messages = [Collections.Generic.List[string]]::new()
    try { & "$fakeTests/CheckStarterMeat.ps1" @options 6>&1 | ForEach-Object { $messages.Add([string]$_) } }
    catch {
        $reason = $_.Exception.Message
        if (!$problem -or $reason -cnotmatch '^Invalid Starter Meat ') { throw }
    }
    $output = $messages.ToArray()
    $archives = @($output -cmatch '^\[ShopArchive\]')
    if (!$problem -and $Only -eq 'Release' -and $shops) {
        if (!$fixture.Id -or $archives.Count -ne 1 -or $archives[0] -cne "[ShopArchive] starter=$($fixture.Id)" -or
            $output[-1] -cne $archives[0]) { throw 'Wrong validated Starter archive.' }
    } elseif ($archives.Count) { throw "Unexpected Starter archive for $problem." }
    if ($problem -and !$reason) { throw "Accepted invalid Starter Meat $problem." }
    $expected = if ($problem -eq 'guard') { 'roots guard finally' } else { "roots guard $branches finally" }
    if (($steps -join ' ') -cne $expected) { throw "Wrong Starter Meat guard sequence ($steps)." }
    foreach ($key in $settings[1..6]) {
        if ([Environment]::GetEnvironmentVariable($key) -cne 'inherited') { throw "Did not restore $key." }
    }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
    if (!$problem) {
        $pairs = if ($Only) { 1 } else { 2 }
        if (@($output -ceq "PASS Hub shop inventory for $pairs paired session(s).").Count -ne [int]$shops.IsPresent) {
            throw 'Missing or unexpected Hub inventory proof.'
        }
        $wanted = @()
        if ($Only -eq 'Release') { $wanted += 'PASS Starter Meat Release seed=-2000510018 layout=A494C8EC' }
        if (!$Only -or $Only -eq 'Guest') { $wanted += 'PASS Starter Meat Guest seed=-2000510018 layout=A494C8EC' }
        if (!$Only -or $Only -eq 'Host') { $wanted += 'PASS Starter Meat Host seed=-2000510018 layout=705BC31F' }
        if (!$Only) { $wanted += 'PASS Starter Meat eligibility changed the Upper Reach layout.' }
        if ((($output -cmatch '^PASS Starter Meat ') -join '|') -cne ($wanted -join '|')) { throw 'Wrong Starter Meat proof.' }
    }
}

try {
    [Environment]::SetEnvironmentVariable('RETUBED_ROOT',[NullString]::Value)
    foreach ($key in $settings[1..6]) { [Environment]::SetEnvironmentVariable($key,'inherited') }
    $fakeProject = "$fixtureRoot/ModDev/Coop"
    $fakeTests = [IO.Directory]::CreateDirectory("$fakeProject/tests").FullName
    $fakeScripts = [IO.Directory]::CreateDirectory("$fakeProject/scripts").FullName
    $dummy = Join-Path ([IO.Directory]::CreateDirectory("$fakeProject/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](1,2,3))
    Copy-Item -LiteralPath "$PSScriptRoot/CheckStarterMeat.ps1" -Destination $fakeTests
    Set-Content -LiteralPath "$fakeTests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $fixtureRoot) { throw 'Wrong isolated install.' }
    $steps.Add('roots')
    'save'
    'vault'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'save,vault') { throw 'Wrong guard paths.' }
    $steps.Add('guard')
    try {
        if ($problem -eq 'guard') { throw 'Invalid Starter Meat synthetic guard failure.' }
        & $Action
        if ($problem -eq 'guardAfter') { throw 'Invalid Starter Meat guard after successful release.' }
    } finally { $steps.Add('finally') }
}
'@
    Set-Content -LiteralPath "$fakeScripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[switch]$FacilityShuffle,[guid]$Session)
if (!$Pair -or !$Campaign -or !$FacilityShuffle -or $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or
    $env:RETUBED_COOP_TRIAL_STARTER_ROOM -cnotin 'guest','host','release' -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne (2 + [int]$shops.IsPresent) -or
    ($shops -and $env:RETUBED_COOP_TRIAL_HUB_SHOPS -cne $Session.ToString()) -or
    (!$shops -and (Test-Path Env:RETUBED_COOP_TRIAL_HUB_SHOPS)) -or
    (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) {
    throw 'Wrong Starter Meat launcher settings.'
}
Write-StarterFixture $Session $env:RETUBED_COOP_TRIAL_STARTER_ROOM
'@
    Test-StarterWrapper
    Test-StarterWrapper -shops
    Test-StarterWrapper -Only Release -shops
    foreach ($fault in 'shopVersion','shopExtra','shopOrders','shopReceipt','noCheckpoint','peerCard','probeStale','guardAfter') {
        Test-StarterWrapper $fault Release -shops
    }
    Write-Host 'PASS one eligible Starter checkpoint GUID after paired verification and guard cleanup.'
    Test-StarterWrapper probeDisabled Guest
    foreach ($fault in 'probeNone','probeStale','probeOther','probeCount','probeMissing','probeDuplicate','probeWrongDef',
        'probeWrongFlag','probeTruncated','probeTwice','probeLate') {
        Test-StarterWrapper $fault Guest -shops
    }
    Test-StarterWrapper probeStale Host Host -shops
    Test-StarterWrapper -Only Guest
    Test-StarterWrapper -Only Host
    Test-StarterWrapper -Only Release
    Test-StarterWrapper extraNative Host
    foreach ($fault in 'wrongAsset','wrongReader','unlocked','downedId','heldId','wrongFlag','stringFlag','otherFlag','noCheckpoint','sameDoor','doorRange','readerRange',
        'zeroCard','overflowCard','controlRange','earlyRelease','peerDoor','peerReader','peerControl','peerCard',
        'writeGuest','twoOpens','changedCard','wrongOrder','extra','unchangedHost') {
        Test-StarterWrapper $fault Release
    }
    foreach ($peerName in 'Host','Guest') {
        $last = if ($peerName -eq 'Host') { 8 } else { 7 }
        foreach ($index in 0..$last) {
            Test-StarterWrapper "omit$peerName$index" Release
            Test-StarterWrapper "repeat$peerName$index" Release
        }
    }
    Test-StarterWrapper guard
    Test-StarterWrapper identical
    Test-StarterWrapper crossWeather
    Test-StarterWrapper hidden Host
    foreach ($side in 'Host','Guest') {
        $last = if ($side -eq 'Host') { 10 } else { 11 }
        foreach ($index in 0..$last) {
            Test-StarterWrapper "omit$index" Guest $side
            Test-StarterWrapper "repeat$index" Guest $side
        }
    }
    foreach ($fault in 'profile','plugin','version','role','raw','route','level','seed','order','eligible','effective',
        'nativeAfter','nativeBefore','office','misplaced','lock','position','weather','hash','count','foreign','summary','exception','crash','noLog','noSummary') {
        Test-StarterWrapper $fault Guest
    }
    Write-Host 'PASS isolated Starter Meat trials, paired generation, L0 release, rejection cases and guard cleanup.'
} finally {
    foreach ($key in $keep.Keys) {
        if ($null -eq $keep[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$keep[$key]) }
    }
    $target = Get-Item -LiteralPath $fixtureRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic Starter Meat path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
