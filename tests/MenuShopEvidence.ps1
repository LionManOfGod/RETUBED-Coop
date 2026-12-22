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
        'Assert-MenuCompanion','Assert-MenuSlots','Invoke-MenuPair') {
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
    $flags = "$Root/profiles/$run/$nativeFile"
    Write-JsonGzip $flags @{Flags=@{$starter=2}}
    Expect-MenuError { Assert-MenuLog $Side $Root $Started } 'Native Starter flag no longer absent.'
    Write-JsonGzip $flags @{Flags=@{}}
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
            $vars['RETUBED_COOP_MENU_SHOPS'] -cne $run -or $vars['RETUBED_MENU_EXERCISE'] -cne $run -or
            $vars['RETUBED_COOP_SMOKE'] -cne '0' -or $vars['RETUBED_COOP_PAIR'] -cne '0' -or
            $vars.ContainsKey('RETUBED_MENU_HELD_SCANNER') -or $vars.ContainsKey('RETUBED_MENU_SWAP_ROLES') -or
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
        [IO.File]::WriteAllLines($path,[string[]]($lines -replace 'actor=-82','actor=-81'))
        Expect-MenuError { Assert-MenuLog $side $root $started } 'Wrong '
        [IO.File]::WriteAllText("$root/BepInEx/plugins/MenuExercise72.dll",'tamper')
        Expect-MenuError { Confirm-MenuLoader $root } 'Changed menu plugin'
    }
    Test-MenuSwapSlots
    Write-Host 'PASS role swap, scanner compatibility, fresh campaign identities and native Starter isolation.'
    # Simulate the dynamic scope of Invoke-SoloGuard. Its Roots parameter is
    # unrelated to the role-to-lab dictionary used for process creation.
    function Test-MenuInvocation([string[]]$Roots,[bool]$FailGuest,[switch]$Early) {
        if ($Early) { $barriers = [IO.Directory]::CreateDirectory("$workspace/early").FullName }
        $mock = @{}
        $invocations = [Collections.Generic.List[string]]::new()
        $disposed = [Collections.Generic.List[object]]::new()
        $errorText = $null
        try { Invoke-MenuPair -PairRoots $menuRoots -GuestDelaySeconds 0 }
        catch { $errorText = $_.Exception.Message }
        if (($invocations -join ',') -cne 'Host,Guest' -or $disposed.Count -ne 2 -or
            ($FailGuest -and $errorText -cne 'Guest menu launcher or game failed.') -or (!$FailGuest -and !$Early -and $errorText) -or
            ($Early -and $errorText -cne 'Guest exited before both menu retirements.') -or
            (Test-Path -LiteralPath "$barriers/abort") -ne ($FailGuest -or $Early)) { throw "Wrong menu sequence ($errorText)." }
    }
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
