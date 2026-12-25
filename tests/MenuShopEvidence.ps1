# Extract just the tested functions. Start-MenuLauncher is deliberately excluded
# and replaced below, so the real process APIs and user profile paths are unreachable.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/ShopProfiles.ps1"
$errors = $null
$tree = [Management.Automation.Language.Parser]::ParseFile("$PSScriptRoot/CheckMenuShop.ps1",[ref]$null,[ref]$errors)
if ($errors) { throw $errors[0] }
foreach ($fn in $tree.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) {
    if ($fn.Name -in 'Confirm-MenuLoader',
        'New-MenuRoot','Get-MenuStartInfo','Assert-MenuBarriers','Assert-MenuLog',
        'Get-MenuMerchantFlag','Assert-MenuCheckpoint','Read-MenuSave','Assert-MenuMerchantDisk',
        'Assert-MenuQuit','Assert-MenuTravel','Assert-MenuCompanion','Assert-MenuSlots','Get-MenuBarrierHint','Get-MenuFailureHint','Invoke-MenuPair') {
        . ([scriptblock]::Create($fn.Extent.Text))
    }
}
function Start-MenuLauncher([Diagnostics.ProcessStartInfo]$Info) {
    $expectedSide = if ($invocations.Count) { 'Guest' } else { 'Host' }
    $expectedRoot = $menuRoots[$expectedSide]
    $vars = $Info.EnvironmentVariables
    if (!$expectedRoot -or $vars['RECOMPLAUNCHER_DATA'] -cne $expectedRoot -or
        $vars['RETUBED_COOP_DATA'] -cne [IO.Path]::GetFullPath("$expectedRoot/profiles/$run") -or
        $vars['RETUBED_LOGS'] -cne [IO.Path]::GetFullPath("$expectedRoot/logs") -or
        !$Info.Arguments.Contains([IO.Path]::GetFullPath("$expectedRoot/BepInEx/core/BepInEx.Preloader.dll"))) {
        throw 'Mixed menu roots.'
    }
    $invocations.Add($expectedSide)
    $proc = [pscustomobject]@{ HasExited=($expectedSide -eq 'Guest'); ExitCode=[int]($failGuest -and $expectedSide -eq 'Guest') }
    $proc | Add-Member -MemberType ScriptMethod -Name Dispose -Value { $disposed.Add($this) }
    $proc | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($milliseconds) $true }
    if ($expectedSide -eq 'Host') { $mock.First = $proc } else { $mock.First.HasExited = $true }
    @{ Process=$proc; Output=[Threading.Tasks.Task]::FromResult('game exited, code 0'); Done=$false }
}

function Test-ScannerProof([string]$Side,[string]$Root,[string]$Path,[string[]]$Normal,[datetime]$Started) {
    $heldScanner = $true
    $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
    if ($vars['RETUBED_MENU_HELD_SCANNER'] -cne $run) { throw 'Missing scanner launch token.' }
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side scanner grip."
    $prefix = "role=$Side cycle=1"
    $held = "[Scanner] held $prefix hand=Left"
    $disconnect = "[MenuShop] disconnect $prefix"
    $pending = "[Scanner] pending $prefix frames=2 ms=500"
    $released = "[Scanner] released $prefix source=Player"
    $proof = @(foreach ($line in $Normal) {
        if ($line -ceq $disconnect) { $held; $line; $pending; $released } else { $line }
    })
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    Assert-MenuLog $Side $Root $Started
    $heldScanner = $false
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side menu disconnect."
    $heldScanner = $true
    [IO.File]::WriteAllLines($Path,[string[]]($proof -replace 'ms=500','ms=9999'))
    Assert-MenuLog $Side $Root $Started
    foreach ($invalid in 'frames=1 ms=500','frames=2 ms=499','frames=2 ms=10000','frames=2147483648 ms=500') {
        [IO.File]::WriteAllLines($Path,[string[]]($proof -replace 'frames=2 ms=500',$invalid))
        Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side pending scanner"
    }
    foreach ($fault in 'held','pending','release','right','wrongRole','late','duplicate','forced','cycle2') {
        $bad = switch ($fault) {
            'held' { $proof -cne $held }
            'pending' { $proof -cne $pending }
            'release' { $proof -cne $released }
            'right' { $proof -replace 'hand=Left','hand=Right' }
            'wrongRole' { $proof -replace 'pending role=\w+','pending role=Other' }
            'late' { foreach ($entry in $proof) {
                if ($entry -ceq $pending) { $released } elseif ($entry -ceq $released) { $pending } else { $entry }
            } }
            'duplicate' { foreach ($entry in $proof) { $entry; if ($entry -ceq $pending) { $entry } } }
            'forced' { $proof -replace 'source=Player','source=Forced' }
            'cycle2' { foreach ($entry in $proof) {
                if ($entry -ceq "[MenuShop] disconnect role=$Side cycle=2") { $held.Replace('cycle=1','cycle=2') }
                $entry
            } }
        }
        [IO.File]::WriteAllLines($Path,[string[]]$bad)
        Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side "
    }
}

function Test-MenuSwapProof([string]$Side,[string]$Root,[string]$Path,[string[]]$Normal,[datetime]$Started) {
    $swapRoles = $true
    $role = if ($Side -eq 'Host') { 'Guest' } else { 'Host' }
    $stationError = if ($role -eq 'Host') { 'Missing menu host.' } else { 'Missing private guest arrival.' }
    $prefix = "role=$role cycle=2"
    $key = 'scene=-777 store=41 merchant=56'
    $receipt = "[MenuShop] PASS swapped $prefix profile=True fresh=True mask=0 stash=0 balance=0"
    $proof = @(
        foreach ($line in $Normal) {
            $line
            if ($line.StartsWith('[MenuShop] PASS retired ')) { break }
        }
        if ($role -eq 'Host') { '[Hub] Hosting from respawner station.' }
        else { '[Hub] Private unicast room joined.'; '[Hub] PASS guest emerged from central respawner.' }
        "[MenuShop] active $prefix $key actor=0 tills=2"
        $receipt
        "[MenuShop] disconnect $prefix"
        "[MenuShop] PASS retired $prefix $key neutral=True actorGone=True tills=2"
    )
    [IO.File]::WriteAllLines($Path,$Normal)
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } $stationError
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    Assert-MenuLog $Side $Root $Started
    $swapRoles = $false
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Missing '
    $swapRoles = $true
    $heldScanner = $true
    $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
    if ($vars['RETUBED_MENU_SWAP_ROLES'] -cne $run -or $vars['RETUBED_MENU_HELD_SCANNER'] -cne $run) {
        throw 'Missing combined swap and scanner token.'
    }
    $combined = foreach ($line in $proof) {
        if ($line -ceq "[MenuShop] disconnect role=$Side cycle=1") {
            "[Scanner] held role=$Side cycle=1 hand=Left"
            $line
            "[Scanner] pending role=$Side cycle=1 frames=3 ms=620"
            "[Scanner] released role=$Side cycle=1 source=Player"
        } else { $line }
    }
    [IO.File]::WriteAllLines($Path,[string[]]$combined)
    Assert-MenuLog $Side $Root $Started
    $heldScanner = $false
    foreach ($mutation in 'profile=False','fresh=False','mask=1','stash=1','balance=1','actor=12',"role=$Side cycle=2") {
        $field = $mutation.Split('=')[0]
        $pattern = if ($field -eq 'role') { $prefix } else { "$field=(True|0)" }
        [IO.File]::WriteAllLines($Path,[string[]]($proof -creplace $pattern,$mutation))
        Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side "
    }
    [IO.File]::WriteAllLines($Path,[string[]]($proof -cne $receipt))
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side swapped campaign."
    [IO.File]::WriteAllLines($Path,[string[]]($proof -creplace 'cycle=2 scene=-777','cycle=2 scene=-888'))
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Wrong $Side menu identities."
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    Test-MerchantChoice $Side $Root $Path $proof $Started
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    $flags = "$Root/profiles/$run/$nativeFile"
    Write-JsonGzip $flags @{Flags=@{$starter=2}}
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Native Starter flag no longer absent.'
    Write-JsonGzip $flags @{Flags=@{}}
}

function Test-MerchantChoice([string]$Side,[string]$Root,[string]$Path,[string[]]$SwapProof,[datetime]$Started) {
    $profile = "$Root/profiles/$run"
    $registration = [int]($Side -eq 'Host')
    $bits = @{Hoarding=16; Pocket=4; Fashion=8}
    foreach ($merchant in $bits.Keys) {
        $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
        if ($vars['RETUBED_MENU_MERCHANT'] -cne $merchant -or $vars['RETUBED_MENU_SWAP_ROLES'] -cne $run) {
            throw 'Missing merchant swap selection.'
        }
        $bit = $bits[$merchant]
        $proof = @(foreach ($line in $SwapProof) {
            $line
            if ($line -cmatch '^\[MenuShop\] (active|PASS retired) (role=\w+ cycle=([12])) ') {
                $key = $Matches[2]
                $mask = if ($Matches[3] -eq '1') { $bit } else { 0 }
                if ($Matches[1] -ceq 'active') {
                    "[MenuMerchant] active $key target=$merchant bit=$bit mask=$mask registered=$registration"
                } else {
                    "[MenuMerchant] PASS restored $key target=$merchant registered=$registration locked=4"
                }
            }
        })
        [IO.File]::WriteAllLines($Path,[string[]]$proof)
        Assert-MenuLog $Side $Root $Started
        foreach ($fault in 'target','bit','mask','count','registration','missing') {
            $bad = switch ($fault) {
                'target' { $proof -replace 'target=\w+','target=Other' }
                'bit' { $proof -replace 'bit=\d+','bit=2' }
                'mask' { $proof -replace 'mask=0 registered','mask=4 registered' }
                'count' { $proof -replace 'locked=4','locked=3' }
                'registration' { $proof -replace "registered=$registration locked","registered=$(1-$registration) locked" }
                'missing' { $proof -cnotmatch '^\[MenuMerchant\] active ' }
            }
            [IO.File]::WriteAllLines($Path,[string[]]$bad)
            Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Invalid $Side merchant"
        }
        $flag = Get-MenuMerchantFlag $merchant
        $sample = "$Root/sample/WorkOrders.json.gz"
        $record = @{CoopFlags=@{$flag=2}; ObjectiveProgress=@{}; RunningWorkOrdersRefs=@()
            TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@()}
        Write-JsonGzip $sample $record
        Assert-MenuCheckpoint $sample
        $record.CoopFlags[$starter] = 2
        Write-JsonGzip $sample $record
        Expect-MenuError { Assert-MenuCheckpoint $sample } 'Expected only the saved Starter merchant.'
        Write-JsonGzip "$profile/$nativeFile" @{Flags=@{$flag=2}}
        Assert-MenuMerchantDisk $profile $true $true
        Expect-MenuError { Assert-MenuMerchantDisk $profile $false $false } 'Wrong native merchant rescue.'
        Write-JsonGzip "$profile/$nativeFile" @{Flags=@{}}
        Expect-MenuError { Assert-MenuMerchantDisk $profile $true $true } 'Wrong native merchant rescue.'
        $stores = Join-Path (Split-Path -Parent "$profile/$nativeFile") 'Stores.json.gz'
        $store = $flag.Replace('/FacilityFlag/FoundMerchant_','/Store/StoreHub_')
        Write-JsonGzip $stores @{storeStates=@{$store=@{}}}
        Expect-MenuError { Assert-MenuMerchantDisk $profile $false $false } 'Native merchant stock changed.'
        Remove-Item -LiteralPath $stores
    }
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    $merchant = $null
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Unexpected $Side merchant proof."
}

function Test-NativeMenuSwap {
    $nativeStarter = $true
    $swapRoles = $true
    $run = [guid]::NewGuid().ToString('D')
    $workspace = Join-Path $lab "menu-$run"
    $menuRoots = @{}
    foreach ($side in 'Host','Guest') {
        $root = New-MenuRoot $side
        $menuRoots[$side] = $root
        $profile = [IO.Path]::GetFullPath("$root/profiles/$run")
        Assert-ShopDisk $profile $true
        if ((Test-Path -LiteralPath "$profile/SaveData/Profile0/footlong.base/Stores.json.gz") -or
            ($side -eq 'Guest' -and (Test-Path -LiteralPath "$root/coop"))) { throw 'Unexpected seeded store or co-op slot.' }
        Expect-MenuError { New-MenuRoot $side } 'Expected an unused native menu profile.'
        $vars = (Get-MenuStartInfo $root).EnvironmentVariables
        if ($vars['RETUBED_MENU_SWAP_ROLES'] -cne $run -or $vars['RETUBED_MENU_NATIVE_STARTER'] -cne $run -or
            $vars.ContainsKey('RETUBED_MENU_HELD_SCANNER') -or $vars.ContainsKey('RETUBED_MENU_TRAVEL')) {
            throw 'Incorrect native swap environment.'
        }
        $path = [IO.Path]::GetFullPath("$root/logs/player_20261222_010101.log")
        $count = if ($side -eq 'Host') { 13 } else { 9 }
        $identity = 'scene=-777 store=41 merchant=56'
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $profile"
            "[NativeStarter] original role=$side cycle=1 raw=2 visible=True boxes=$count actor=-81"
            foreach ($cycle in 1,2) {
                $role = if ($cycle -eq 1) { $side } elseif ($side -eq 'Host') { 'Guest' } else { 'Host' }
                $prefix = "role=$role cycle=$cycle"
                if ($role -eq 'Host') { '[Hub] Hosting from respawner station.' }
                else { '[Hub] Private unicast room joined.'; '[Hub] PASS guest emerged from central respawner.' }
                "[MenuShop] active $prefix $identity actor=-81 tills=2"
                if ($cycle -eq 2) { "[MenuShop] PASS swapped $prefix profile=True fresh=True mask=0 stash=0 balance=0" }
                "[NativeStarter] active $prefix raw=2 visible=$($cycle -eq 1) boxes=$count"
                "[MenuShop] disconnect $prefix"
                "[MenuShop] PASS retired $prefix $identity neutral=True original=True tills=2"
                "[NativeStarter] PASS restored $prefix raw=2 visible=True boxes=$count"
            }
        )
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        [IO.File]::WriteAllLines("$path.summary.txt",[string[]]@($path,'exceptions: 0 (0 distinct)','no crash'))
        Assert-MenuLog $side $root $started
        $nativeStarter = $false
        Expect-MenuError { Assert-MenuLog $side $root $started } "Unexpected $side native proof."
        $nativeStarter = $true
        foreach ($fault in 'baseline','zero','replaced','visible','hidden','raw','count','retired','missing') {
            $bad = switch ($fault) {
                'baseline' { $lines -cnotlike '*original role=*' }
                'zero' { $lines -creplace 'actor=-81','actor=0' }
                'replaced' { $lines -creplace 'actor=-81 tills','actor=-82 tills' }
                'visible' { $lines -creplace 'visible=False','visible=True' }
                'hidden' { $lines -creplace 'visible=True boxes=(\d+)$','visible=False boxes=$1' }
                'raw' { $lines -creplace 'cycle=2 raw=2','cycle=2 raw=1' }
                'count' { $lines -creplace "boxes=$count$",'boxes=8' }
                'retired' { $lines -creplace 'original=True','actorGone=True' }
                'missing' { $lines -cnotlike '*PASS restored*' }
            }
            [IO.File]::WriteAllLines($path,[string[]]$bad)
            Expect-MenuError { Assert-MenuLog $side $root $started } "Invalid $side "
        }
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        Write-JsonGzip "$profile/$nativeFile" @{Flags=@{}}
        Expect-MenuError { Assert-MenuLog $side $root $started } 'Lost native Starter rescue.'
    }
}

function Test-MenuSwapSlots {
    Assert-MenuSlots $menuRoots
    $swapRoles = $true
    $fresh = "$($menuRoots.Guest)/coop/slot-1/WorkOrders.json.gz"
    if (Test-Path -LiteralPath "$($menuRoots.Guest)/coop") { throw 'Unexpected opposite slot copy.' }
    Assert-ShopPath (Split-Path -Parent $fresh) -Create
    [IO.File]::Copy($source,$fresh)
    Expect-MenuError { Assert-MenuSlots $menuRoots } 'Unexpected merchant in empty host slot.'
    Write-JsonGzip $fresh @{CoopFlags=@{}; ObjectiveProgress=@{}; RunningWorkOrdersRefs=@()
        TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@()}
    foreach ($name in 'player.id','slot-1/campaign.id') {
        foreach ($root in $menuRoots.Values) { [IO.File]::WriteAllBytes("$root/coop/$name",[guid]::NewGuid().ToByteArray()) }
    }
    Assert-MenuSlots $menuRoots
    foreach ($name in 'player.id','slot-1/campaign.id') {
        $id = "$($menuRoots.Guest)/coop/$name"
        $old = [IO.File]::ReadAllBytes($id)
        [IO.File]::Copy("$($menuRoots.Host)/coop/$name",$id,$true)
        Expect-MenuError { Assert-MenuSlots $menuRoots } 'Invalid menu identity'
        [IO.File]::WriteAllBytes($id,[guid]::Empty.ToByteArray())
        Expect-MenuError { Assert-MenuSlots $menuRoots } 'Invalid menu identity'
        [IO.File]::WriteAllBytes($id,$old)
    }
}

function Test-GrindBarriers([datetime]$Started) {
    $travel = $true
    $grindDisconnect = $true
    $barriers = [IO.Directory]::CreateDirectory("$workspace/grind").FullName
    $names = 'Host.1.code','Host.1.active','Guest.1.active','Host.1.grinding','Guest.1.detached',
        'Host.1.recovered','Guest.1.rejoined','Guest.1.facility','Host.1.facility','Host.2.active','Guest.2.active',
        'Guest.2.retired','Host.2.retired'
    for ($i=0; $i -lt $names.Count; $i++) {
        $file = "$barriers/$($names[$i])"
        $value = if ($i -eq 0) { '000000112345' } else { $run }
        [IO.File]::WriteAllText($file,$value)
        [IO.File]::SetLastWriteTimeUtc($file,$Started.AddMilliseconds(100*($i+1)))
    }
    Assert-MenuBarriers $Started
    $grindDisconnect = $false
    Expect-MenuError { Assert-MenuBarriers $Started } 'Wrong menu barrier count.'
    $grindDisconnect = $true
    foreach ($i in 3..6) {
        $file = "$barriers/$($names[$i])"
        [IO.File]::SetLastWriteTimeUtc($file,$Started.AddMilliseconds(50))
        Expect-MenuError { Assert-MenuBarriers $Started } 'Wrong menu travel barrier order.'
        [IO.File]::SetLastWriteTimeUtc($file,$Started.AddMilliseconds(100*($i+1)))
    }
    [IO.File]::WriteAllText("$barriers/Guest.1.rejoined",[guid]::NewGuid().ToString('D'))
    Expect-MenuError { Assert-MenuBarriers $Started } 'Foreign menu barrier.'
}

function Test-PaidGrindProof([string]$Side,[string]$Root,[string]$Path,[datetime]$Started,[string[]]$Free) {
    $paid = $true
    $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
    if ($vars['RETUBED_MENU_PAID'] -cne $run -or $vars['RETUBED_MENU_HELD_ITEM'] -cne $run) {
        throw 'Missing paid grind settings.'
    }
    $funded = '[GrindPay] funded price=75 unlock=True'
    if ($Side -eq 'Guest') {
        Assert-MenuLog $Side $Root $Started $paidPair
        [IO.File]::WriteAllLines($Path,[string[]]($Free + $funded))
        Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Unexpected Guest paid grind proof.'
        return
    }
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Invalid paid grind funding.'
    $proof = @(foreach ($line in $Free) {
        if ($line.StartsWith('[GrindItem] held ')) { $funded }
        if ($line.StartsWith('[GrindTrial] accepted ')) { '[GrindPay] reserved attempt=1 available=0 disk=75' }
        if ($line.StartsWith('[GrindTrial] recovered ')) { '[GrindPay] cancelled available=75 disk=75' }
        $line -creplace 'free=True','free=False'
        if ($line.StartsWith('[MenuTravel] launch ')) { '[GrindPay] reserved attempt=2 available=0 disk=75' }
        if ($line.StartsWith('[Campaign] Generated ')) { '[GrindPay] PASS charges=1 available=0 disk=0 backup=75 solo=True' }
    })
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    Assert-MenuLog $Side $Root $Started $paidPair
    $paid = $false
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Unexpected Host paid grind proof.'
    $paid = $true
    foreach ($entry in $proof -cmatch '^\[GrindPay\]') {
        Expect-MenuError { Assert-MenuTravel $Side ($proof -cne $entry) @{} } 'Invalid '
        $bad = [Collections.Generic.List[string]]::new([string[]]$proof)
        $i = $bad.IndexOf($entry)
        $bad.Insert($i,$entry)
        Expect-MenuError { Assert-MenuTravel $Side $bad.ToArray() @{} } 'Invalid '
        $bad.RemoveAt($i)
        $bad.RemoveAt($i)
        $bad.Insert($i-1,$entry)
        Expect-MenuError { Assert-MenuTravel $Side $bad.ToArray() @{} } 'Invalid '
    }
    $changes = @{
        'price=75'='price=72'; 'unlock=True'='unlock=False'; 'reserved attempt=1'='reserved attempt=2'
        'available=0 disk=75'='available=75 disk=75'; 'cancelled available=75'='cancelled available=0'
        'cancelled available=75 disk=75'='cancelled available=75 disk=0'; 'free=False'='free=True'
        'attempt=2 available=0 disk=75'='attempt=2 available=0 disk=0'; 'charges=1'='charges=2'
        'disk=0 backup=75'='disk=75 backup=75'; 'backup=75'='backup=0'; 'solo=True'='solo=False'
    }
    foreach ($field in $changes.Keys) {
        Expect-MenuError { Assert-MenuTravel $Side ($proof -creplace $field,$changes[$field]) @{} } 'Invalid '
    }
    foreach ($price in '0','-1','075','2147483648') {
        Expect-MenuError { Assert-MenuTravel $Side ($proof -creplace '=75(?= |$)',"=$price") @{} } 'Invalid '
    }
    [IO.File]::WriteAllLines($Path,$Free)
}

function Test-HeldGrindProof([string]$Side,[string]$Root,[string]$Path,[datetime]$Started,[string[]]$Plain) {
    $heldItem = $true
    $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
    if ($vars.ContainsKey('RETUBED_MENU_PAID') -or $vars['RETUBED_MENU_HELD_ITEM'] -cne $run -or $vars['RETUBED_MENU_GRIND_DISCONNECT'] -cne $run -or
        $vars['RETUBED_MENU_TRAVEL'] -cne $run) { throw 'Missing held grind settings.' }
    $key = 'item=-123 body=456'
    $grip = "[GrindItem] held hand=Left $key collisions=True"
    if ($Side -eq 'Guest') {
        Assert-MenuLog $Side $Root $Started $heldPair
        Test-PaidGrindProof $Side $Root $Path $Started $Plain
        [IO.File]::WriteAllLines($Path,[string[]]($Plain + $grip))
        Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Unexpected Guest held grind proof.'
        return
    }
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Invalid held grind item.'
    $proof = @(foreach ($line in $Plain) {
        if ($line.StartsWith('[GrindTrial] accepted ')) {
            $grip
            "[GrindItem] suppressed $key collisions=False noDrop=True noGrab=True"
        }
        if ($line.StartsWith('[GrindTrial] recovered ')) {
            "[GrindItem] restored $key collisions=True held=True"
            "[GrindItem] PASS $key timers=expired regrab=True drops=2 source=Player removed=True"
        }
        $line
    })
    [IO.File]::WriteAllLines($Path,[string[]]$proof)
    Assert-MenuLog $Side $Root $Started $heldPair
    Test-PaidGrindProof $Side $Root $Path $Started $proof
    $heldItem = $false
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Unexpected Host held grind proof.'
    $heldItem = $true
    foreach ($entry in $proof -cmatch '^\[GrindItem\]') {
        Expect-MenuError { Assert-MenuTravel $Side ($proof -cne $entry) @{} } 'Invalid '
        $duplicate = [Collections.Generic.List[string]]::new([string[]]$proof)
        $duplicate.Insert($duplicate.IndexOf($entry),$entry)
        Expect-MenuError { Assert-MenuTravel $Side $duplicate.ToArray() @{} } 'Invalid '
    }
    $bad = @{
        'hand=Left'='hand=Right'; 'item=-123'='item=0'; 'body=456'='body=-123'
        'restored item=-123'='restored item=123'; 'body=456 collisions=False'='body=457 collisions=False'
        'collisions=False'='collisions=True'; 'collisions=True held=True'='collisions=False held=True'
        'noDrop=True'='noDrop=False'; 'noGrab=True'='noGrab=False'; 'held=True'='held=False'
        'timers=expired'='timers=active'; 'regrab=True'='regrab=False'; 'drops=2'='drops=1'
        'source=Player'='source=Forced'; 'removed=True'='removed=False'
    }
    foreach ($field in $bad.Keys) {
        Expect-MenuError { Assert-MenuTravel $Side ($proof -creplace $field,$bad[$field]) @{} } 'Invalid '
    }
    foreach ($id in '2147483648','-2147483649','-0','01') {
        Expect-MenuError { Assert-MenuTravel $Side ($proof -creplace 'body=456',"body=$id") @{} } 'Invalid '
    }
}

function Test-GrindProof([string]$Side,[string]$Root,[string]$Path,[datetime]$Started,[string[]]$Normal) {
    $grindDisconnect = $true
    $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
    if ($vars['RETUBED_MENU_GRIND_DISCONNECT'] -cne $run -or $vars['RETUBED_MENU_TRAVEL'] -cne $run -or $vars.ContainsKey('RETUBED_MENU_HELD_ITEM')) {
        throw 'Missing interrupted grind settings.'
    }
    $attempt = if ($Side -eq 'Host') {
        '[GrindTrial] accepted attempt=1 player=True seed=False'
        '[Campaign] Party changed before launch. Returning to the Hub station.'
        '[GrindTrial] recovered attempt=1 departed=True starts=0 extruded=True'
    } else {
        '[GrindTrial] guest station disconnect attempt=1'
        '[GrindTrial] guest retired attempt=1'
        '[Hub] Private unicast room joined.'
        '[Hub] PASS guest emerged from central respawner.'
    }
    $attempt += "[GrindTrial] rejoined role=$Side profile=True stream=True"
    $generation = '[Facility] Beginning level generation of extref://footlong.base/FLevel_Bunker1_UpperReach and seed 1662047190. Weather is extref:///'
    $events = @(
        foreach ($line in $Normal) {
            if ($line.StartsWith('[Campaign] Generated ')) {
                if ($Side -eq 'Guest') { '[Campaign] Loading host campaign seed=-2000510018' }
                $generation
            }
            $line
            if ($line.StartsWith("[MenuShop] active role=$Side cycle=1 ")) { $attempt }
        }
    )
    [IO.File]::WriteAllLines($Path,[string[]]$events)
    Assert-MenuLog $Side $Root $Started $grindPair
    Test-HeldGrindProof $Side $Root $Path $Started $events
    [IO.File]::WriteAllLines($Path,[string[]]$events)
    $grindDisconnect = $false
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Unexpected $Side interrupted grind."
    $grindDisconnect = $true
    Expect-MenuError { Assert-MenuTravel $Side $Normal @{} } 'Invalid '
    $first = [array]::IndexOf($events,$attempt[0])
    for ($i=$first; $i -lt $first+$attempt.Count; $i++) {
        $bad = [Collections.Generic.List[string]]::new([string[]]$events)
        $bad.RemoveAt($i)
        Expect-MenuError { Assert-MenuTravel $Side $bad.ToArray() @{} } 'Invalid '
        $bad.Insert($i,$events[$i])
        $bad.Insert($i,$events[$i])
        Expect-MenuError { Assert-MenuTravel $Side $bad.ToArray() @{} } 'Invalid '
    }
    $bad = [Collections.Generic.List[string]]::new([string[]]$events)
    $bad.Insert($first+1,$generation)
    Expect-MenuError { Assert-MenuTravel $Side $bad.ToArray() @{} } 'Invalid '
    foreach ($change in 'stream=False','attempt=2','profile=False','seed 1662047191') {
        $pattern = if ($change.StartsWith('seed ')) { 'seed 1662047190' } else { $change.Split('=')[0] + '=(True|1)' }
        Expect-MenuError { Assert-MenuTravel $Side ($events -creplace $pattern,$change) @{} } 'Invalid '
    }
    if ($Side -eq 'Host') {
        foreach ($change in 'starts=1','extruded=False','departed=False','player=False','seed=True') {
            $pattern = $change.Split('=')[0] + '=(True|False|0)'
            Expect-MenuError { Assert-MenuTravel $Side ($events -creplace $pattern,$change) @{} } 'Invalid '
        }
    }
}

function Test-MenuTravelBarriers([datetime]$Started) {
    $travel = $true
    $barriers = [IO.Directory]::CreateDirectory("$workspace/travel").FullName
    [IO.File]::WriteAllText("$barriers/Host.1.code",'000000112345')
    foreach ($phase in '1.active','1.facility','2.active','2.retired') {
        foreach ($side in 'Guest','Host') { [IO.File]::WriteAllText("$barriers/$side.$phase",$run) }
    }
    Assert-MenuBarriers $Started
    $mid = "$barriers/Host.1.facility"
    [IO.File]::SetLastWriteTimeUtc($mid,$Started.AddMilliseconds(100))
    Expect-MenuError { Assert-MenuBarriers $Started } 'Wrong menu travel barrier order.'
    [IO.File]::Move($mid,"$barriers/Host.1.retired")
    Expect-MenuError { Assert-MenuBarriers $Started } 'Wrong menu travel barrier order.'
    [IO.File]::WriteAllText("$barriers/Host.2.code",'000000112345')
    Expect-MenuError { Assert-MenuBarriers $Started } 'Wrong menu barrier count.'
}

function Test-MenuTravelProof([string]$Side,[string]$Root,[string]$Path,[datetime]$Started,[hashtable]$Pair) {
    $travel = $true
    $vars = (Get-MenuStartInfo $Root).EnvironmentVariables
    if ($vars['RETUBED_MENU_TRAVEL'] -cne $run -or $vars.ContainsKey('RETUBED_MENU_GRIND_DISCONNECT')) { throw 'Missing menu travel token.' }
    $local = if ($Side -eq 'Host') { 2 } else { 1 }
    $lines = @(
        "[Recomp] user data folder (-recomp-userdata): $([IO.Path]::GetFullPath("$Root/profiles/$run"))"
        if ($Side -eq 'Host') { '[Hub] Hosting from respawner station.' }
        else { '[Hub] Private unicast room joined.'; '[Hub] PASS guest emerged from central respawner.' }
        "[MenuShop] active role=$Side cycle=1 scene=-777 store=41 merchant=56 actor=-81 tills=2"
        if ($Side -eq 'Host') {
            '[MenuTravel] launch role=Host seed=-2000510018 free=True'
            '[Campaign] Host started through native campaign menu.'
        }
        '[Campaign] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=42 layout=BA7702FD'
        "[MenuTravel] facility role=$Side stage=0 starter=$local eligible=False rooms=0"
        if ($Side -eq 'Host') { '[MenuTravel] pull role=Host exit=2 available=True' }
        '[Campaign] Party extracting to Hub.'
        if ($Side -eq 'Host') { '[History] Saved run biome=0 stage=0 died=False score=10' }
        '[Campaign] Leaving extraction scoreboard for Hub.'
        '[Info   :Multiplayer by LionManOfGod] Reopened co-op Hub after extraction.'
        if ($Side -eq 'Guest') { '[Hub] PASS guest emerged from central respawner.' }
        "[MenuShop] active role=$Side cycle=2 scene=-778 store=42 merchant=57 actor=-82 tills=2"
        "[MenuTravel] PASS returned role=$Side fresh=True profile=True campaign=True mask=2"
        "[MenuShop] disconnect role=$Side cycle=2"
        "[MenuShop] PASS retired role=$Side cycle=2 scene=-778 store=42 merchant=57 neutral=True actorGone=True tills=2"
    )
    [IO.File]::WriteAllLines($Path,[string[]]$lines)
    Assert-MenuLog $Side $Root $Started $Pair
    $travel = $false
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } "Unclean $Side menu trial."
    $travel = $true
    Test-GrindProof $Side $Root $Path $Started $lines
    $bad = @{
        'UpperReach'='InfectedReach'; 'seed=-2000510018 level'='seed=1 level'; 'layout=BA7702FD'='layout=00000000'
        "starter=$local"='starter=0'; 'eligible=False'='eligible=True'; 'rooms=0'='rooms=1'
        'Party extracting'='Squad wiped'; 'after extraction'='after squad wipe'
        'profile=True'='profile=False'; 'campaign=True'='campaign=False'; 'mask=2'='mask=0'
    }
    if ($Side -eq 'Host') {
        $bad['free=True']='free=False'; $bad['exit=2']='exit=0'; $bad['died=False']='died=True'
    }
    foreach ($pattern in $bad.Keys) {
        Expect-MenuError { Assert-MenuTravel $Side ($lines -creplace $pattern,$bad[$pattern]) @{} } 'Invalid '
    }
    foreach ($part in 'scene=-778','store=42','merchant=57','actor=-82') {
        $old = @{'scene=-778'='scene=-777';'store=42'='store=41';'merchant=57'='merchant=56';'actor=-82'='actor=-81'}
        Expect-MenuError { Assert-MenuTravel $Side ($lines -creplace $part,$old[$part]) @{} } 'Stale '
    }
    Expect-MenuError { Assert-MenuTravel $Side ($lines + $lines[-1]) @{} } 'Invalid '
    if ($Side -eq 'Guest') {
        $other = @{ Host=$Pair.Host }
        Expect-MenuError { Assert-MenuTravel $Side ($lines -creplace 'BA7702FD','CA7702FD') $other } 'Mismatched menu travel pair.'
        Expect-MenuError { Assert-MenuTravel $Side ($lines -creplace 'PASS guest emerged','Private unicast room joined') @{} } 'Missing private guest arrival.'
    }
}

function Test-ActiveMenuQuit {
    $activeQuit = $true
    $run = [guid]::NewGuid().ToString('D')
    $workspace = Join-Path $lab "menu-$run"
    $barriers = [IO.Directory]::CreateDirectory("$workspace/barriers").FullName
    $menuRoots = @{}
    $started = [datetime]::UtcNow.AddSeconds(-3)
    [IO.File]::WriteAllText("$barriers/Host.1.code",'000000112345')
    foreach ($entry in 'Host.1.active','Guest.1.active','Host.1.quit','Guest.1.quit') {
        [IO.File]::WriteAllText("$barriers/$entry",$run)
    }
    Assert-MenuBarriers $started
    foreach ($side in 'Host','Guest') {
        $root = New-MenuRoot $side
        $menuRoots[$side] = $root
        $vars = (Get-MenuStartInfo $root).EnvironmentVariables
        if ($vars['RETUBED_MENU_ACTIVE_QUIT'] -cne $run) { throw 'Missing active quit launch token.' }
        $profile = [IO.Path]::GetFullPath("$root/profiles/$run")
        Write-JsonGzip "$profile/$nativeFile" @{Flags=@{}}
        $path = [IO.Path]::GetFullPath("$root/logs/player_20261222_010102.log")
        [IO.File]::WriteAllLines("$path.summary.txt",[string[]]@($path,'exceptions: 0 (0 distinct)','no crash'))
        $network = "[MenuNetwork] PASS role=$side setup=2 back=1 lan=1 privateLoopback=True external=0"
        $opening = @(
            "[Recomp] user data folder (-recomp-userdata): $profile"
            $network
            if ($side -eq 'Host') { '[Hub] Hosting from respawner station.' }
            else { '[Hub] Private unicast room joined.'; '[Hub] PASS guest emerged from central respawner.' }
            "[MenuShop] active role=$side cycle=1 scene=-777 store=41 merchant=56 actor=-81 tills=2"
        )
        if ($side -eq 'Host') {
            $slot = "$root/coop/slot-1"
            $primary = "$slot/WorkOrders.json.gz"
            [IO.File]::Copy($primary,"$primary.bak")
            $before = (Get-FileHash -LiteralPath $primary).Hash
            $request = '[MenuQuit] request role=Host cycle=1 connected=True'
            $receipt = "[MenuQuit] PASS role=Host cycle=1 saves=1 teardown=0 before=$before after=$before"
            # A real save can leave identical bytes. The callback counters prove one write.
            Assert-MenuQuit $side $root @($request,$receipt)
            Write-JsonGzip $primary @{CoopFlags=@{$starter=2}; ObjectiveProgress=@{trial=1}; RunningWorkOrdersRefs=@()
                TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@()}
            $after = (Get-FileHash -LiteralPath $primary).Hash
            $changed = $receipt.Replace("after=$before","after=$after")
            $proof = $opening + @($request,$changed)
            foreach ($invalid in 'saves=0','saves=2','teardown=1') {
                $pattern = $invalid.Split('=')[0] + '=.'
                Expect-MenuError { Assert-MenuQuit $side $root @($request,($changed -replace $pattern,$invalid)) } 'Invalid host quit receipt.'
            }
            Expect-MenuError { Assert-MenuQuit $side $root @($request.Replace('True','False'),$changed) } 'Invalid host quit receipt.'
            Expect-MenuError { Assert-MenuQuit $side $root @($request,$receipt) } 'Wrong menu quit checkpoint'
            Expect-MenuError { Assert-MenuQuit $side $root @($request,$changed.Replace($before,$after)) } 'Wrong menu quit checkpoint'
            [IO.File]::WriteAllText("$slot/WorkOrders.pending.json.gz",'partial')
            Expect-MenuError { Assert-MenuQuit $side $root @($request,$changed) } 'Wrong menu quit checkpoint'
            Remove-Item -LiteralPath "$slot/WorkOrders.pending.json.gz"
        } else {
            $receipt = '[MenuQuit] PASS role=Guest cycle=1 host=True'
            $proof = $opening + $receipt
            Expect-MenuError { Assert-MenuQuit $side $root @($receipt.Replace('True','False')) } 'Invalid guest quit receipt.'
        }
        [IO.File]::WriteAllLines($path,[string[]]$proof)
        Assert-MenuLog $side $root $started
        foreach ($bad in $null,$network.Replace("role=$side","role=Other"),$network.Replace('external=0','external=1'),
            $network.Replace('setup=2','setup=1'),$network.Replace('back=1','back=0'),$network.Replace('lan=1','lan=0'),
            $network.Replace('privateLoopback=True','privateLoopback=False')) {
            $mutated = @($proof[0]) + @($bad | Where-Object { $_ }) + $proof[2..($proof.Count-1)]
            [IO.File]::WriteAllLines($path,[string[]]$mutated)
            Expect-MenuError { Assert-MenuLog $side $root $started } "Invalid $side network setup proof."
        }
        [IO.File]::WriteAllLines($path,[string[]]($proof + $network))
        Expect-MenuError { Assert-MenuLog $side $root $started } "Invalid $side network setup proof."
        $late = @($proof | Where-Object { $_ -cne $network }) + $network
        [IO.File]::WriteAllLines($path,[string[]]$late)
        Expect-MenuError { Assert-MenuLog $side $root $started } "Invalid $side network setup proof."
        [IO.File]::WriteAllLines($path,[string[]]$proof)
        $activeQuit = $false
        Expect-MenuError { Assert-MenuLog $side $root $started } "Unexpected $side quit proof."
        [IO.File]::WriteAllLines($path,[string[]]$opening)
        Expect-MenuError { Assert-MenuLog $side $root $started } "Unexpected $side network setup proof."
        $activeQuit = $true
        foreach ($extra in $proof[-1],"[MenuShop] disconnect role=$side cycle=1") {
            [IO.File]::WriteAllLines($path,[string[]]($proof + $extra))
            Expect-MenuError { Assert-MenuLog $side $root $started } "Invalid $side menu shutdown."
        }
    }
    Test-MenuInvocation @('protected') $false
    [IO.File]::SetLastWriteTimeUtc("$barriers/Guest.1.quit",$started.AddMilliseconds(50))
    Expect-MenuError { Assert-MenuBarriers $started } 'Wrong menu quit barrier order.'
    [IO.File]::WriteAllText("$barriers/Guest.1.quit",'wrong')
    Expect-MenuError { Assert-MenuBarriers $started } 'Foreign menu barrier.'
    Remove-Item -LiteralPath "$barriers/Guest.1.quit"
    Expect-MenuError { Assert-MenuBarriers $started } 'Wrong menu barrier count.'
    Test-MenuInvocation @('protected') $false -Early
    Write-Host 'PASS synthetic active quit, forced save count, checkpoint backup and clean guest exit.'
}

function Test-MenuFailureHints {
    $barriers = [IO.Directory]::CreateDirectory("$workspace/privacy").FullName
    $secret = "000000112345 $run $workspace sample-secret"
    if ((Get-MenuBarrierHint) -cne 'none') { throw 'Unexpected empty barrier hint.' }
    [IO.File]::WriteAllText("$barriers/Host.1.code",'000000112345')
    [IO.File]::WriteAllText("$barriers/Host.1.active-$run",$secret)
    [IO.File]::WriteAllText("$barriers/abort",$secret)
    if ((Get-MenuBarrierHint) -cne 'Host.1.ready') { throw 'Unsafe menu barrier diagnostic.' }
    $root = "$workspace/diagnostics"
    Assert-ShopPath "$root/logs" -Create
    if ((Get-MenuFailureHint $root) -cne 'log-unavailable') { throw 'Expected missing menu log.' }
    $path = "$root/logs/player_$run.log"
    $unrelated = "[Error  :Another app] $secret"
    [IO.File]::WriteAllText($path,$unrelated)
    if ((Get-MenuFailureHint $root) -cne 'no-companion-error') { throw 'Read unrelated error.' }
    $prefix = '[Error  :MenuExercise72] System.InvalidOperationException:'
    $cases = @{
        'Campaign screen not ready: panel=False'='panel-inactive'
        'Campaign screen never became ready'='campaign-screen'
        'Panel approach failed'='panel-approach'
        'Host extraction was not accepted'='extraction'
        'Merchant fault'='shop-projection'
        'Timed out or cancelled'='timeout-or-cancel'
        'Unknown failure'='companion-error'
    }
    foreach ($reason in $cases.Keys) {
        [IO.File]::WriteAllLines($path,[string[]]@($unrelated,"$prefix $reason $secret","$prefix Secondary $secret"))
        if ((Get-MenuFailureHint $root) -cne $cases[$reason]) { throw 'Incorrect or unsafe menu failure category.' }
    }
    [IO.File]::WriteAllText("$root/logs/player_other.log",$secret)
    if ((Get-MenuFailureHint $root) -cne 'log-unavailable') { throw 'Ambiguous menu diagnostic.' }
}

function Write-JsonGzip([string]$Path,$Data) {
    Assert-ShopPath (Split-Path -Parent $Path) -Create
    $stream = [IO.Compression.GZipStream]::new([IO.File]::Create($Path),[IO.Compression.CompressionMode]::Compress)
    $writer = [IO.StreamWriter]::new($stream)
    try { $writer.Write((@{Version=0;Data=$Data} | ConvertTo-Json -Depth 6 -Compress)) }
    finally { $writer.Dispose() }
}
function Expect-MenuError([scriptblock]$Check,[string]$Expected) {
    try { & $Check }
    catch { if (!$_.Exception.Message.StartsWith($Expected)) { throw }; return }
    throw "Expected rejection $Expected"
}

$run = [guid]::NewGuid().ToString('D')
$leaf = "synthetic-$run"
$temp = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build')).FullName
$install = (New-Item -ItemType Directory -Path "$temp/$leaf").FullName
try {
    $nativeFile = 'SaveData/Profile0/footlong.base/Flags.json.gz'
    $starter = 'extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat'
    $project = [IO.Path]::GetFullPath("$install/ModDev/Coop")
    $lab = [IO.Path]::GetFullPath("$project/build/lab")
    $menuRoots = @{}
    $companion = "$project/tests"
    [void][IO.Directory]::CreateDirectory("$companion/MenuExercise72")
    [void][IO.Directory]::CreateDirectory("$project/build")
    Expect-MenuError { Assert-MenuCompanion $project } 'Missing menu companion.'
    $target = "$project/build/MenuExercise72.dll"
    [IO.File]::WriteAllText($target,'companion')
    Expect-MenuError { Assert-MenuCompanion $project } 'Missing companion source'
    foreach ($dependency in 'BuildMenuExercise.ps1','MenuExercise72/MenuExercise72.cs') { [IO.File]::WriteAllText("$companion/$dependency",'source') }
    [IO.File]::SetLastWriteTimeUtc($target,[datetime]::UtcNow.AddMinutes(1))
    Assert-MenuCompanion $project
    foreach ($dependency in 'BuildMenuExercise.ps1','MenuExercise72/MenuExercise72.cs') {
        [IO.File]::SetLastWriteTimeUtc("$companion/$dependency",[datetime]::UtcNow.AddMinutes(2))
        Expect-MenuError { Assert-MenuCompanion $project } "Stale menu companion relative to $dependency"
        [IO.File]::SetLastWriteTimeUtc("$companion/$dependency",[datetime]::UtcNow)
    }
    $workspace = Join-Path $lab "menu-$run"
    $barriers = Join-Path $workspace 'barriers'
    $game = "$install/game"
    $python = "$install/python.exe"
    $roles = 'Host','Guest'
    $heldScanner = $false
    $swapRoles = $false
    $travel = $false
    $nativeStarter = $false
    $activeQuit = $false
    $merchant = $null
    $travelPair = @{}
    $grindPair = @{}
    $heldItem = $false
    $paid = $false
    $paidPair = @{}
    $heldPair = @{}
    $grindDisconnect = $false
    $source = "$lab/fixture/WorkOrders.json.gz"
    $files = @{}
    $hashes = @{}
    $core = [IO.Directory]::CreateDirectory("$install/recompdata/mods/BepInEx/core").FullName
    [IO.File]::WriteAllText("$core/BepInEx.Preloader.dll",'dummy')
    foreach ($name in 'RetubedCoop.dll','MenuExercise72.dll','Concentus.dll') {
        $files[$name] = "$install/$name"
        [IO.File]::WriteAllText($files[$name],$name)
        $hashes[$name] = (Get-FileHash -LiteralPath $files[$name]).Hash
    }
    [void][IO.Directory]::CreateDirectory($lab)
    Assert-ShopPath $barriers -Create
    Write-JsonGzip $source @{CoopFlags=@{$starter=2}; ObjectiveProgress=@{}; RunningWorkOrdersRefs=@()
        TransientWorkOrdersProcTemplate=@(); CoopReceipts=@(); CoopRolls=@()}
    $sourceHash = (Get-FileHash -LiteralPath $source).Hash
    $started = [datetime]::UtcNow.AddSeconds(-2)
    foreach ($cycle in 1,2) {
        [IO.File]::WriteAllText("$barriers/Host.$cycle.code",'000000112345')
        foreach ($file in "Guest.$cycle.active","Host.$cycle.active","Guest.$cycle.retired","Host.$cycle.retired") {
            [IO.File]::WriteAllText("$barriers/$file",$run)
        }
    }
    Assert-MenuBarriers $started
    Test-MenuTravelBarriers $started
    Test-GrindBarriers $started
    $retired = "$barriers/Guest.1.retired"
    [IO.File]::SetLastWriteTimeUtc($retired,$started.AddMinutes(-1))
    Expect-MenuError { Assert-MenuBarriers $started } 'Stale menu barrier.'
    foreach ($side in $roles) {
        $root = New-MenuRoot $side
        $menuRoots[$side] = $root
        $info = Get-MenuStartInfo $root
        $vars = $info.EnvironmentVariables
        $profile = [IO.Path]::GetFullPath("$root/profiles/$run")
        if ($vars['RETUBED_COOP_MENU'] -cne '1' -or $vars['RETUBED_COOP_SESSION'] -cne $run -or
            $vars['RETUBED_COOP_BIND'] -cne '127.0.0.1' -or $vars['RETUBED_COOP_TAILSCALE'] -cne '0' -or
            $vars['RETUBED_COOP_VOICE'] -cne 'Off' -or $vars['RETUBED_COOP_CAMPAIGN'] -cne '1' -or
            $vars['RETUBED_COOP_SLOT'] -cne '1' -or $vars['RETUBED_COOP_DATA'] -cne $profile -or $vars['RECOMPLAUNCHER_DATA'] -cne $root -or
            $vars.ContainsKey('RETUBED_COOP_MENU_SHOPS') -or $vars['RETUBED_MENU_EXERCISE'] -cne $run -or
            $vars['RETUBED_COOP_SMOKE'] -cne '0' -or $vars['RETUBED_COOP_PAIR'] -cne '0' -or
            $vars.ContainsKey('RETUBED_MENU_MERCHANT') -or $vars.ContainsKey('RETUBED_MENU_HELD_SCANNER') -or $vars.ContainsKey('RETUBED_MENU_SWAP_ROLES') -or $vars.ContainsKey('RETUBED_MENU_ACTIVE_QUIT') -or $vars.ContainsKey('RETUBED_MENU_TRAVEL') -or $vars.ContainsKey('RETUBED_MENU_NATIVE_STARTER') -or
            $vars.ContainsKey('RETUBED_COOP_HOST') -or ($vars.Keys -like 'RETUBED_COOP_TRIAL_*') -or
            !$info.Arguments.Contains($profile)) { throw 'Wrong child settings.' }
        Write-JsonGzip "$profile/$nativeFile" @{ Flags=@{} }
        $path = [IO.Path]::GetFullPath("$root/logs/player_20261222_010000.log")
        $lines = @(
            "[Recomp] user data folder (-recomp-userdata): $profile"
            foreach ($cycle in 1,2) {
                if ($side -eq 'Host') { '[Hub] Hosting from respawner station.' }
                else { '[Hub] Private unicast room joined.'; '[Hub] PASS guest emerged from central respawner.' }
                $key = "role=$side cycle=$cycle"
                "[MenuShop] active $key scene=-777 store=41 merchant=56 actor=-8$cycle tills=2"
                "[MenuShop] disconnect $key"
                "[MenuShop] PASS retired $key scene=-777 store=41 merchant=56 neutral=True actorGone=True tills=2"
            }
        )
        [IO.File]::WriteAllLines($path,[string[]]$lines)
        [IO.File]::WriteAllLines("$path.summary.txt",[string[]]@($path,'exceptions: 0 (0 distinct)','no crash'))
        Assert-MenuLog $side $root $started
        Test-ScannerProof $side $root $path $lines $started
        Test-MenuSwapProof $side $root $path $lines $started
        Test-MenuTravelProof $side $root $path $started $travelPair
        [IO.File]::WriteAllLines($path,[string[]]($lines -replace 'actor=-82','actor=-81'))
        Expect-MenuError { Assert-MenuLog $side $root $started } 'Wrong '
        [IO.File]::WriteAllText("$root/BepInEx/plugins/MenuExercise72.dll",'tamper')
        Expect-MenuError { Confirm-MenuLoader $root } 'Changed menu plugin'
    }
    if ($paidPair.Count -ne 2) { throw 'Incomplete paid pair.' }
    if ($heldPair.Count -ne 2) { throw 'Incomplete held-item pair.' }
    Write-Host 'PASS paid reservation, cancellation, retry, single charge and free-mode isolation.'
    Write-Host 'PASS held-item identity and collision state across interrupted grind and retry.'
    if ($grindPair.Count -ne 2) { throw 'Incomplete interrupted grind pair.' }
    Write-Host 'PASS interrupted grind, recovery, realignment and single launch checks.'
    if ($travelPair.Count -ne 2) { throw 'Incomplete travel pair.' }
    Write-Host 'PASS synthetic menu travel, layout, ownership, barriers and fresh shop after extraction.'
    Write-Host 'PASS synthetic Hoarding, Pocket and Fashion swap masks, registration, stock and native flags.'
    Test-NativeMenuSwap
    Write-Host 'PASS synthetic unlocked native role swap, visibility, retained sellers and box counts.'
    Test-MenuSwapSlots
    Write-Host 'PASS role swap, scanner compatibility, fresh campaign identities and native Starter isolation.'
    # Simulate the dynamic scope of Invoke-SoloGuard. Its Roots parameter is
    # unrelated to the role-to-lab dictionary used for process creation.
    function Test-MenuInvocation([string[]]$Roots,[bool]$FailGuest,[switch]$Early) {
        $expectedEarly = if ($activeQuit) { 'Guest exited without a menu quit receipt.' } else { 'Guest exited before both menu retirements.' }
        if ($Early -and !$activeQuit) { $barriers = [IO.Directory]::CreateDirectory("$workspace/early").FullName }
        $mock = @{}
        $invocations = [Collections.Generic.List[string]]::new()
        $disposed = [Collections.Generic.List[object]]::new()
        $errorText = $null
        $warnings = @()
        try { Invoke-MenuPair -PairRoots $menuRoots -GuestDelaySeconds 0 3>&1 | ForEach-Object { $warnings += [string]$_ } }
        catch { $errorText = $_.Exception.Message }
        if ($FailGuest -or $Early) {
            if ($warnings.Count -ne 2 -or
                $warnings[0] -cnotmatch '\AMenu Host launcher exit=0 latest=(none|(?:Host|Guest)\.[12]\.(?:active|retired|ready|quit)) diagnostic=no-companion-error\z' -or
                $warnings[1] -cne ($warnings[0].Replace('Menu Host','Menu Guest').Replace('exit=0',"exit=$([int]$FailGuest)"))) {
                throw 'Expected only bounded menu failure summaries.'
            }
        } elseif ($warnings.Count) { throw 'Unexpected successful menu diagnostics.' }
        if (($invocations -join ',') -cne 'Host,Guest' -or $disposed.Count -ne 2 -or
            ($FailGuest -and $errorText -cne 'Guest menu launcher or game failed.') -or (!$FailGuest -and !$Early -and $errorText) -or
            ($Early -and $errorText -cne $expectedEarly) -or
            (Test-Path -LiteralPath "$barriers/abort") -ne ($FailGuest -or $Early)) { throw "Wrong menu sequence ($errorText)." }
    }
    Test-ActiveMenuQuit
    Test-MenuFailureHints
    Test-MenuInvocation @('protected') $false
    Test-MenuInvocation @('protected') $false -Early
    Test-MenuInvocation @('protected') $true
    Write-Host 'PASS both scanner roles, pending bounds, release order and normal mode isolation.'
    Write-Host 'PASS synthetic isolated menu roots, process arguments, barrier timing, identities and plugin tamper checks.'
} finally {
    $test = Get-Item -LiteralPath $install
    if ($test.Name -cne $leaf -or $test.Parent.FullName -ne $temp -or
        ($test.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected synthetic folder.' }
    Remove-Item -LiteralPath $test.FullName -Force -Recurse
}
