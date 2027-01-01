[CmdletBinding()]
param(
    [ValidateSet('Off','Listen','PushToTalk')]
    [string]$Voice = 'Listen',
    [switch]$Smoke,
    [switch]$Tailscale,
    [switch]$Campaign,
    [switch]$ResumeCampaign,
    [switch]$FacilityShuffle,
    [ValidateRange(1,99)]
    [int]$CampaignSlot = 1,
    [switch]$Bank,
    [switch]$Threat,
    [switch]$SwitchTargets,
    [switch]$ReturnFire,
    [switch]$Magazine,
    [switch]$Rifle,
    [switch]$Pistol,
    [switch]$Handoff,
    [switch]$Revive,
    [switch]$Combat,
    [switch]$Pair,
    [ipaddress]$BindAddress = '127.0.0.1',
    [ipaddress]$HostAddress,
    [guid]$Session = [guid]::Empty,
    [string]$Root = $env:RETUBED_ROOT,
    [switch]$ThirdObserver
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$Root) { $Root = Split-Path -Parent (Split-Path -Parent $project) }
$Root = (Resolve-Path -LiteralPath $Root).Path
# A gravity storm would look like a capsule that also affected the host.
if ($env:RETUBED_COOP_TRIAL_EFFECTS -eq '1' -and !$env:RETUBED_COOP_TRIAL_SEED) { $env:RETUBED_COOP_TRIAL_SEED = '-1973774458' }
if ($SwitchTargets) {
    if ($Pair -or $HostAddress -or $ReturnFire -or $env:RETUBED_COOP_TRIAL_ARMOR -eq '1') {
        throw 'Run -SwitchTargets with the simulated guest and no armor or return-fire trial.'
    }
    $Threat = $true
}
if ($Rifle) {
    if ($Magazine -or $Pistol) { throw 'Run -Rifle separately from pistol trials.' }
    $Handoff = $true
}
if ($Bank) {
    if ($Campaign -or $Threat -or $ReturnFire -or $Magazine -or $Pistol -or $Handoff -or $Revive) {
        throw 'Run -Bank separately from other trials.'
    }
    $Pair = $true
    $Combat = $true
}
if ($ResumeCampaign -and (!$Campaign -or $HostAddress)) { throw 'Use -ResumeCampaign on the campaign host only.' }
if ($Campaign) {
    if ($Pair -and $env:RETUBED_COOP_TRIAL_CHAIN -eq '1' -and
        ($env:RETUBED_COOP_TRIAL_NEXT -ne '1' -or ($env:RETUBED_COOP_TRIAL_ALTERNATE -eq '1' -and $env:RETUBED_COOP_TRIAL_FULL -ne '1') -or
         $env:RETUBED_COOP_TRIAL_HUB_EXIT -eq '1' -or $env:RETUBED_COOP_TRIAL_WIPE -eq '1')) {
        throw 'The three-facility trial needs TRIAL_NEXT=1 with alternate, early Hub exit and wipe trials off.'
    }
    if ($Threat -or $ReturnFire -or $Magazine -or $Pistol -or $Handoff -or $Revive) {
        throw 'Run -Campaign separately from Hub trials.'
    }
    if ($Smoke -and !$Pair) { throw 'Use -Pair -Campaign for desktop testing.' }
    $Combat = $true
}
if ($Magazine) { $Pistol = $true }
if ($Pistol) { $Handoff = $true }
if ($Handoff) {
    if ($Revive -or $Threat -or $ReturnFire) { throw 'Run -Handoff separately from other trials.' }
    $Pair = $true
    $Combat = $true
}
if ($Revive) {
    if ($Threat -or $ReturnFire) { throw 'Run -Revive separately from guard trials.' }
    $Pair = $true
    $Combat = $true
}
if ($ReturnFire) {
    $Pair = $true
    $Threat = $true
}
$active = Get-Process -Name RETUBED -ErrorAction SilentlyContinue | Where-Object { $_.Path -ne "$Root\RETUBED.exe" }
if ($active -and !($Pair -and $HostAddress)) { throw 'Close the game before starting the lab.' }
if ($Threat) { $Smoke = $true }
if ($Pair) {
    $Smoke = $true
    if ($HostAddress -and !$HostAddress.Equals([ipaddress]::Loopback)) { throw 'Pair mode is loopback only.' }
}
if ($Smoke -and (($HostAddress -and !$Pair) -or !$BindAddress.Equals([ipaddress]::Loopback))) {
    throw 'Smoke mode is loopback only.'
}
if ($ThirdObserver -and (!$Pair -or !$Smoke -or !$Campaign -or $Session -eq [guid]::Empty -or
    $CampaignSlot -ne 1 -or $ResumeCampaign -or $FacilityShuffle -or $Tailscale -or $Voice -ne 'Listen')) {
    throw 'Run -ThirdObserver only with a fresh OutfitLoss pair and explicit session.'
}
if ($HostAddress -and $Session -eq [guid]::Empty) { throw 'Join with the session ID from the host.' }
if ($Session -eq [guid]::Empty) { $Session = [guid]::NewGuid() }
$privatePeers = ''
if ($Tailscale) {
    if ($Smoke -or $Pair -or $HostAddress -or $PSBoundParameters.ContainsKey('Session') -or
        $PSBoundParameters.ContainsKey('BindAddress') -or ($Combat -and !$Campaign)) {
        throw 'Use -Tailscale with the Hub station, without direct connection or trial options.'
    }
    $network = & "$PSScriptRoot\Resolve-Tailnet.ps1"
    $BindAddress = $network.Address
    $privatePeers = $network.Peers
}
$game = Join-Path $Root 'recompdata\game'
$python = Join-Path $Root 'app\python\python.exe'
$lab = Join-Path $project 'build\lab'
if ($Pair) {
    $role = if ($HostAddress) { 'Guest' } else { 'Host' }
    if ($ThirdObserver) {
        if ($HostAddress) {
            $role = $env:RETUBED_COOP_TRIAL_ROLE
            if ($role -cnotin 'Guest','Observer') { throw 'Only the observer launcher may attach its clients.' }
        }
        . "$project/tests/ThirdLauncher.ps1"
        Assert-ThirdLaunch -LabRoot $lab -Id $Session -Role $role
    }
    $lab = Join-Path $lab "Pair$role"
}
$loader = Join-Path $lab 'BepInEx'
if ($FacilityShuffle) {
    $shuffleFile = Join-Path $Root 'ModDev/FacilityShuffle/FacilityShuffle.dll'
    if (!(Test-Path -LiteralPath $shuffleFile -PathType Leaf)) {
        throw 'Install Facility Shuffle in ModDev/FacilityShuffle on each PC first.'
    }
    # Keep optional plugins out of subsequent normal launches.
    $loader = Join-Path $lab 'Shuffle/BepInEx'
}
$profile = Join-Path $lab "profiles\$Session"
$logs = Join-Path $lab 'logs'
if (!(Test-Path -LiteralPath "$game\winhttp.dll")) { throw 'Enable the local BepInEx loader first.' }
if (!(Test-Path -LiteralPath "$project\build\RetubedCoop.dll")) { throw 'Run Build.ps1 first.' }
if ($Smoke) { & "$project/tests/CheckLabBuild.ps1" -Project $project }
New-Item -ItemType Directory -Force -Path "$loader\core","$loader\plugins",$logs,$profile | Out-Null
Copy-Item "$Root\recompdata\mods\BepInEx\core\*.dll" "$loader\core" -Force
Copy-Item "$project\build\RetubedCoop.dll" "$loader\plugins" -Force
Copy-Item "$project\build\Concentus.dll","$project\build\Voices" "$loader\plugins" -Recurse -Force
if ($FacilityShuffle) { Copy-Item -LiteralPath $shuffleFile -Destination "$loader\plugins" -Force }
$menu = (!$Smoke -and !$HostAddress -and !$PSBoundParameters.ContainsKey('Session') -and !$PSBoundParameters.ContainsKey('BindAddress') -and (!$Combat -or $Campaign)) -or ($Pair -and $Campaign -and $env:RETUBED_COOP_TRIAL_MENU -eq '1')
$variables = @{
    RETUBED_COOP_MENU = [int]$menu
    RETUBED_COOP_REQUIRE_SHUFFLE = [int]$FacilityShuffle.IsPresent
    RETUBED_COOP_TAILSCALE = [int]$Tailscale.IsPresent
    RETUBED_COOP_PEERS = $privatePeers
    RETUBED_COOP_BANK = [int]$Bank.IsPresent
    RETUBED_COOP_RESUME = [int]$ResumeCampaign.IsPresent
    RETUBED_COOP_SLOT = "$CampaignSlot"
    RETUBED_COOP_CAMPAIGN = [int]$Campaign.IsPresent
    RETUBED_COOP_VOICE = $Voice
    RETUBED_COOP_SESSION = "$Session"
    RETUBED_COOP_BIND = "$BindAddress"
    RETUBED_COOP_HOST = "$HostAddress"
    RETUBED_COOP_DATA = $profile
    RETUBED_COOP_SMOKE = [int]$Smoke.IsPresent
    RETUBED_COOP_COMBAT = [int]$Combat.IsPresent
    RETUBED_COOP_MAGAZINE = [int]$Magazine.IsPresent
    RETUBED_COOP_RIFLE = [int]$Rifle.IsPresent
    RETUBED_COOP_PISTOL = [int]$Pistol.IsPresent
    RETUBED_COOP_HANDOFF = [int]$Handoff.IsPresent
    RETUBED_COOP_REVIVE = [int]$Revive.IsPresent
    RETUBED_COOP_REPLY = [int]$ReturnFire.IsPresent
    RETUBED_COOP_THREAT = [int]$Threat.IsPresent
    RETUBED_COOP_TRIAL_SWITCH = [int]$SwitchTargets.IsPresent
    RETUBED_COOP_PAIR = [int]$Pair.IsPresent
    RETUBED_LOGS = $logs
    RECOMPLAUNCHER_DATA = $lab
}
if ($ThirdObserver) {
    $variables.RETUBED_COOP_TRIAL_THIRD = "$Session"
    $variables.RETUBED_COOP_TRIAL_ROLE = $role
    if ($role -ceq 'Observer') {
        foreach ($suffix in 'DISCONNECT','REPAIR','HAND_STACK','OUTFIT_LOSS') {
            $variables["RETUBED_COOP_TRIAL_$suffix"] = ''
        }
    }
} elseif ($env:RETUBED_COOP_TRIAL_THIRD -or $env:RETUBED_COOP_TRIAL_ROLE) {
    # Stale child environment must never opt a different run into the observer fixture.
    $variables.RETUBED_COOP_TRIAL_THIRD = ''
    $variables.RETUBED_COOP_TRIAL_ROLE = ''
}
$guest = $null
$failureMarker = $null
$shopHostMarker = $null
$shopTrial = $Smoke -and $Pair -and $Campaign -and !$menu -and !$ResumeCampaign -and $CampaignSlot -eq 1 -and
    $env:RETUBED_COOP_TRIAL_HUB_SHOPS -ceq "$Session" -and $env:RETUBED_COOP_TRIAL_GIVE -ceq 'hidden' -and
    $env:RETUBED_COOP_TRIAL_SHOP_RESCUED -cin 'host','guest','slot','empty' -and !$env:RETUBED_COOP_TRIAL_REJOIN
if ($Smoke -and $Pair -and $Campaign -and !$HostAddress -and ($shopTrial -or (
    $env:RETUBED_COOP_TRIAL_TRADE_PARK -eq '1' -and $env:RETUBED_COOP_TRIAL_TRADE -eq '1' -and
    $env:RETUBED_COOP_TRIAL_REJOIN -eq 'write'))) {
    # Bind the failure signal to this launch even when reusing a disposable profile.
    $nonce = [guid]::NewGuid().ToString('N')
    $variables.RETUBED_COOP_TRIAL_GUEST_NONCE = $nonce
    $failureMarker = Join-Path $profile "guest-failed.$nonce"
    if ($shopTrial) {
        # CheckShopRestore prepares and checks both fresh profile directories before launch.
        $shopHostMarker = Join-Path $project "build/lab/PairGuest/profiles/$Session/host-failed.$nonce"
    }
}
$previous = @{}
$flags = @('--hub')
if ($Smoke) {
    $flags += '--desktop','--no-sound'
} elseif ($menu) {
    Write-Host "Use the multiplayer station next to the central Hub respawner."
} elseif (!$HostAddress) {
    Write-Host "Hub session $Session"
}
$flags += '--','--doorstop-enabled','true','--doorstop-target-assembly',"$loader\core\BepInEx.Preloader.dll",
          '-recomp-userdata',$profile
if ($Smoke) { $flags += '-screen-fullscreen','0','-screen-width','960','-screen-height','540' }
try {
    foreach ($name in $variables.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, [string]$variables[$name])
    }
    $started = Get-Date
    if ($Pair -and !$HostAddress -and !$ThirdObserver) {
        $guest = Start-Job -ScriptBlock {
            param($script, $id, $install, $withThreat, $withReply, $withRevive, $withCombat, $withHandoff, $withPistol, $withMagazine, $withCampaign, $withBank, $withRifle, $withShuffle, $failureMarker, $shopTrial, $shopHostMarker)
            if ($failureMarker) { $ErrorActionPreference = 'Stop' }
            try {
                # Stagger both Unity asset loads to limit peak disk and memory pressure.
                Start-Sleep -Seconds 12
                if ($shopHostMarker -and (Test-Path -LiteralPath $shopHostMarker -PathType Leaf)) { return }
                & $script -Pair -FacilityShuffle:$withShuffle -Rifle:$withRifle -Threat:$withThreat -ReturnFire:$withReply -Revive:$withRevive -Handoff:$withHandoff -Pistol:$withPistol -Magazine:$withMagazine -Campaign:$withCampaign -Bank:$withBank -Combat:$withCombat -HostAddress '127.0.0.1' -Session $id -Root $install
                if ($withCampaign -and $env:RETUBED_COOP_TRIAL_REJOIN -eq 'write') {
                    $profiles = Join-Path (Split-Path -Parent (Split-Path -Parent $script)) 'build/lab/PairGuest/profiles'
                    if ($env:RETUBED_COOP_TRIAL_TRY_MISMATCH -eq '1') {
                        $failedReader = [guid]::NewGuid()
                        $failedRoot = New-Item -ItemType Directory -Path "$profiles/$failedReader" -ErrorAction Stop
                        $before = (Get-FileHash -LiteralPath "$profiles/$id/coop/guest.ticket").Hash
                        Copy-Item -LiteralPath "$profiles/$id/coop" -Destination $failedRoot.FullName -Recurse -ErrorAction Stop
                        $env:RETUBED_COOP_TRIAL_REJOIN = 'read'
                        $env:RETUBED_COOP_TRIAL_MENU = '1'
                        $env:RETUBED_COOP_TRIAL_LAYOUT_MISMATCH = '1'
                        try {
                            & $script -Pair -FacilityShuffle:$withShuffle -Campaign -HostAddress '127.0.0.1' -Session $failedReader -Root $install
                        } finally { $env:RETUBED_COOP_TRIAL_LAYOUT_MISMATCH = $null }
                        foreach ($candidate in $failedReader,$id) {
                            if ((Get-FileHash -LiteralPath "$profiles/$candidate/coop/guest.ticket").Hash -cne $before) {
                                throw 'Return ticket changed during layout rejection.'
                            }
                        }
                    }
                    $readers = if ($env:RETUBED_COOP_TRIAL_REPEAT_HANDS -eq '1') { 2 } else { 1 }
                    for ($reader=0; $reader -lt $readers; $reader++) {
                        $fresh = [guid]::NewGuid()
                        $dest = New-Item -ItemType Directory -Path "$profiles/$fresh" -ErrorAction Stop
                        Copy-Item -LiteralPath "$profiles/$id/coop" -Destination $dest.FullName -Recurse -ErrorAction Stop
                        if ($reader -eq 1) { $env:RETUBED_COOP_TRIAL_REPEAT_HANDS = '2' }
                        if ($env:RETUBED_COOP_TRIAL_TRADE_PARK -eq '1') {
                            # The fresh process must recover the purchase without repeating the Hub sale.
                            $env:RETUBED_COOP_TRIAL_TRADE = '0'
                            $env:RETUBED_COOP_TRIAL_TRADE_PARK = '0'
                            $env:RETUBED_COOP_TRIAL_TRADE_LATE = '0'
                        }
                        $env:RETUBED_COOP_TRIAL_REJOIN = 'read'
                        $env:RETUBED_COOP_TRIAL_MENU = '1'
                        if ($env:RETUBED_COOP_TRIAL_COLD_RETURN -ne '1') { Start-Sleep -Seconds 30 }
                        & $script -Pair -FacilityShuffle:$withShuffle -Campaign -HostAddress '127.0.0.1' -Session $fresh -Root $install
                        $id = $fresh
                    }
                }
            } catch {
                # Signal only a failed guest job, never a planned shutdown between processes.
                if ($failureMarker -and (!$shopTrial -or $_.Exception.Data['ShopGuestExit'] -ceq "$id")) {
                    Set-Content -LiteralPath $failureMarker -Value 'failed' -ErrorAction SilentlyContinue
                }
                throw
            }
        } -ArgumentList $PSCommandPath, "$Session", $Root, $Threat.IsPresent, $ReturnFire.IsPresent, $Revive.IsPresent, $Combat.IsPresent, $Handoff.IsPresent, $Pistol.IsPresent, $Magazine.IsPresent, $Campaign.IsPresent, $Bank.IsPresent, $Rifle.IsPresent, $FacilityShuffle.IsPresent, $failureMarker, $shopTrial, $shopHostMarker
    }
    if ($ThirdObserver -and !$HostAddress) {
        Invoke-ThirdLaunch -Launcher $PSCommandPath -Id $Session -Install $Root -Interpreter $python -GameLaunch "$game\launch.py" -GameArgs $flags
        Assert-ThirdLogs -LabRoot "$project\build\lab" -Id $Session -Since $started
        $gameExitCode = 0
    } elseif ($shopTrial) {
        $PSNativeCommandUseErrorActionPreference = $false
        # launch.py can also fail before starting Unity. Require its native exit report.
        $reportedExit = $null
        & $python "$game\launch.py" @flags | ForEach-Object {
            if ($_ -cmatch '^game exited, code (-?[0-9]+)$') { $reportedExit = [long]$Matches[1] }
            $_
        }
        $gameExitCode = $LASTEXITCODE
        if ($gameExitCode -and $null -ne $reportedExit -and
            ($reportedExit -band 4294967295L) -eq ($gameExitCode -band 4294967295L)) {
            if ($HostAddress) {
                $failure = [InvalidOperationException]::new("Hub exited with code $gameExitCode")
                $failure.Data['ShopGuestExit'] = "$Session"
                throw $failure
            }
            # Signal before waiting for the guest, then drain the job normally.
            Set-Content -LiteralPath $shopHostMarker -Value 'failed' -ErrorAction SilentlyContinue
        }
    } else {
        & $python "$game\launch.py" @flags
        $gameExitCode = $LASTEXITCODE
    }
    if ($guest) {
        Wait-Job -Job $guest | Out-Null
        try {
            Receive-Job -Job $guest -ErrorAction Stop
            if ($guest.State -ne 'Completed') { throw "Guest job ended in state $($guest.State)" }
        } catch {
            if ($shopHostMarker -and $gameExitCode) { throw "Shop host exited with code $gameExitCode. Guest job reported $_" }
            throw
        } finally {
            Get-Job -InstanceId $guest.InstanceId -ErrorAction SilentlyContinue | Remove-Job
        }
    }
    if ($Smoke -and $Pair -and $Campaign -and $env:RETUBED_COOP_TRIAL_TRADE_EXTRACT -eq '1' -and
        $env:RETUBED_COOP_TRADE_INTERRUPT) {
        # Only the original disposable host may fail. Both guest launches must shut down cleanly.
        $original = [guid]::ParseExact($env:RETUBED_COOP_TRADE_INTERRUPT,'D')
        $reader = $env:RETUBED_COOP_TRIAL_REJOIN -ceq 'read'
        if ($original -eq [guid]::Empty -or $original.ToString('D') -cne $env:RETUBED_COOP_TRADE_INTERRUPT -or
            $reader -ne ($Session -ne $original) -or ($reader -and !$HostAddress) -or
            (!$reader -and $env:RETUBED_COOP_TRIAL_REJOIN -cne 'write')) {
            throw 'Wrong interrupted purchase process or profile.'
        }
        $runs = @(Get-ChildItem -LiteralPath $logs -File -Filter 'player_*.log' |
            Where-Object { $_.CreationTime -ge $started })
        if ($runs.Count -ne 1) { throw 'Expected one fresh interrupted purchase log per launch.' }
        $log = $runs[0]
        $lines = @(Get-Content -LiteralPath $log.FullName)
        $paths = @($lines -cmatch '^\[Recomp\] user data folder ')
        $report = @(Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3)
        if ($paths.Count -ne 1 -or $paths[0] -ne "[Recomp] user data folder (-recomp-userdata): $profile" -or
            $report.Count -ne 3 -or (Split-Path -Leaf $report[0]) -cne $log.Name -or
            $report[1] -cne 'exceptions: 0 (0 distinct)' -or
            $lines -match '^\[(?:Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\w[\w.]*Exception:') {
            throw 'Wrong profile or exceptions during interrupted purchase.'
        }
        if ($HostAddress -and ($gameExitCode -ne 0 -or $report[2] -cne 'no crash' -or
            @($lines -cmatch '^\[PortTest\] gap coverage final: ').Count -ne 1)) {
            throw 'Expected a clean guest exit during interrupted purchase.'
        }
        if (!$HostAddress -or $reader) {
            $proof = Join-Path $project "build\lab\interrupt-$original"
            foreach ($signal in 'committed','stopped') {
                if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$proof/$signal")) -cne "$original") {
                    throw 'Invalid interrupted purchase signal.'
                }
            }
            $events = @($lines -cmatch '^\[Tube\] PASS (?:committed|blocked|interrupted) before acknowledgement ')
            $pattern = if ($reader) { '^\[Tube\] PASS interrupted before acknowledgement id=[1-9]\d*$' }
                elseif ($env:RETUBED_COOP_TRIAL_BLOCKED_TUBE -eq '1') { '^\[Tube\] PASS blocked before acknowledgement id=[1-9]\d* seed=-?[1-9]\d*$' }
                else { '^\[Tube\] PASS committed before acknowledgement id=[1-9]\d* seed=-?[1-9]\d*$' }
            if ((!$reader -and !$gameExitCode) -or $events.Count -ne 1 -or $events[0] -cnotmatch $pattern) {
                throw 'Missing expected host interruption or reader evidence.'
            }
            Write-Host "PASS interrupted purchase $($log.Name)"
            return
        }
        # The writer follows the normal ticket and quit checks below.
    }
    if ($Smoke -and $Pair -and $Campaign -and $env:RETUBED_COOP_TRIAL_PURCHASE -in 'write','read') {
        $phase = $env:RETUBED_COOP_TRIAL_PURCHASE
        $expected = if ($env:RETUBED_COOP_TRIAL_TRADE -eq '1') { "[Trade] PASS trade restart $phase" } else { "[Store] PASS purchase restart $phase" }
        $log = Get-ChildItem $logs -Filter 'player_*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (!$log -or $log.LastWriteTime -lt $started -or
            !(Select-String -LiteralPath $log.FullName -SimpleMatch "$Session" -Quiet)) { throw "Wrong checkout log for $Session" }
        if ($phase -eq 'write' -and !$HostAddress) {
            if (!$gameExitCode -or !(Test-Path -LiteralPath "$env:RETUBED_COOP_PURCHASE_LAB/committed")) {
                throw 'Expected the disposable host to stop after the sale.'
            }
        } elseif ($gameExitCode -or !(Select-String -LiteralPath $log.FullName -SimpleMatch $expected -Quiet)) {
            throw "Missing purchase restart $phase in $log"
        }
        if (!(Select-String -LiteralPath "$($log.FullName).summary.txt" -Pattern '^exceptions: 0 ' -Quiet) -or
            (Select-String -LiteralPath $log.FullName -Pattern '^\[Error\s+:Multiplayer by LionManOfGod\]' -Quiet)) {
            throw "Checkout trial reported errors in $log"
        }
        Write-Host "Store restart $phase $($log.Name)"
        return
    }
    $abrupt = $Smoke -and $Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_LOST_HOST -ceq "$Session" -and
        $env:RETUBED_COOP_TRIAL_ABRUPT_HOST -ceq "$Session"
    if ($abrupt -and !$HostAddress) {
        if (!$gameExitCode) { throw 'Expected an abnormal exit of the disposable host.' }
    } elseif ($gameExitCode) { throw "Hub exited with code $gameExitCode" }
    if ($Smoke) {
        $log = Get-ChildItem $logs -Filter 'player_*.log' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if ($Campaign -and $Pair -and $HostAddress -and $env:RETUBED_COOP_TRIAL_LAYOUT_MISMATCH -eq '1') {
            if (!$log -or $log.CreationTime -lt $started -or
                @(Select-String -LiteralPath $log.FullName -SimpleMatch '[Rejoin] PASS refused layout ').Count -ne 1) {
                throw 'Missing layout refusal.'
            }
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_REPLACEMENT -ceq "$Session") {
            $proof = if ($HostAddress) { 'stayed in Hub' } else { 'refused' }
            if (!$log -or $log.CreationTime -lt $started -or
                @(Select-String -LiteralPath $log.FullName -SimpleMatch "[Transit] PASS replacement $proof stream=").Count -ne 1) {
                throw 'Missing fresh replacement guest evidence.'
            }
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_LOST_HOST -ceq "$Session") {
            if (!$log -or $log.LastWriteTime -lt $started -or $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018') {
                throw 'Invalid lost host trial launch.'
            }
            $evidence = @{ Profile = $Session; GuestLog = $log.FullName }
            if (!$HostAddress) {
                $peer = Get-ChildItem -LiteralPath "$project/build/lab/PairGuest/logs" -Filter 'player_*.log' -File |
                    Sort-Object LastWriteTime -Descending | Select-Object -First 1
                if (!$peer -or $peer.LastWriteTime -lt $started) { throw 'Missing lost host guest log.' }
                $evidence.GuestLog = $peer.FullName
                $evidence.HostLog = $log.FullName
            }
            & "$project/tests/VerifyLostHost.ps1" @evidence -Abrupt:$abrupt
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_GIVE -eq 'hidden') {
            if (!$log -or $log.LastWriteTime -lt $started -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch "user data folder (-recomp-userdata): $profile" -Quiet) -or
                !(Select-String -LiteralPath "$($log.FullName).summary.txt" -Pattern '^exceptions: 0 ' -Quiet) -or
                (Select-String -LiteralPath $log.FullName -Pattern '^\[Error\s+:Multiplayer by LionManOfGod\]' -Quiet)) {
                throw 'Missing clean Hub visibility trial.'
            }
            $checks = @(Select-String -LiteralPath $log.FullName -Pattern '^\[HubNPC\] PASS')
            $expected = if ($HostAddress) { 'guest' } else { 'host' }
            $cycles = if ($shopTrial -and $env:RETUBED_COOP_TRIAL_SHOP_RESCUED -ceq 'slot' -and
                $env:RETUBED_COOP_TRIAL_SHOP_REPEAT -ceq "$Session") { 2 } else { 1 }
            $pairChecks = @("[HubNPC] PASS $expected hidden","[HubNPC] PASS $expected original visibility restored")
            if (($checks.Line -join [char]10) -cne (($pairChecks * $cycles) -join [char]10)) {
                throw 'Missing hidden or restored NPC evidence.'
            }
            Write-Host "PASS hidden and restored NPC $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_GIVE -in 'threat','threat-read','threat2','threat2-read') {
            if (!$log -or $log.LastWriteTime -lt $started -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch "user data folder (-recomp-userdata): $profile" -Quiet) -or
                !(Select-String -LiteralPath "$($log.FullName).summary.txt" -Pattern '^exceptions: 0 ' -Quiet) -or
                (Select-String -LiteralPath $log.FullName -Pattern '^\[Error\s+:Multiplayer by LionManOfGod\]' -Quiet) -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Delivery] PASS threat Hub complete' -Quiet)) {
                throw "Missing clean threat delivery in $log"
            }
            if (!$HostAddress) {
                $peer = Get-ChildItem "$project/build/lab/PairGuest/logs" -Filter 'player_*.log' |
                    Sort-Object LastWriteTime -Descending | Select-Object -First 1
                if (!$peer -or $peer.LastWriteTime -lt $started -or
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch "user data folder (-recomp-userdata): $project\build\lab\PairGuest\profiles\$Session" -Quiet)) { throw 'Wrong guest log.' }
                $proof = @{ Profile=$Session; HostLog=$log.FullName; GuestLog=$peer.FullName }
                if ($env:RETUBED_COOP_TRIAL_GIVE -in 'threat2','threat2-read') {
                    & "$project/tests/VerifyTwo.ps1" @proof -Reopen:($env:RETUBED_COOP_TRIAL_GIVE -eq 'threat2-read')
                } else {
                    & "$project/tests/VerifyThreat.ps1" @proof -Reopen:($env:RETUBED_COOP_TRIAL_GIVE -eq 'threat-read')
                }
            }
            Write-Host "PASS threat delivery $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_GIVE -eq 'reward') {
            if (!$log -or $log.LastWriteTime -lt $started -or
                !(Select-String -LiteralPath "$($log.FullName).summary.txt" -Pattern '^exceptions: 0 ' -Quiet) -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Delivery] PASS personal reward page after native handoff' -Quiet)) {
                throw "Missing clean delivery payment in $log"
            }
            if (!$HostAddress) {
                $peer = Get-ChildItem "$project\build\lab\PairGuest\logs" -Filter 'player_*.log' |
                    Sort-Object LastWriteTime -Descending | Select-Object -First 1
                $given = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Delivery\] PASS native delivery paid both accounts once for shared offer (\d+)$')
                $retired = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[Delivery\] PASS guest retired shared offer (\d+)$')
                if ($given.Count -ne 2 -or $retired.Count -ne 2 -or
                    $given[0].Matches[0].Groups[1].Value -eq $given[1].Matches[0].Groups[1].Value -or
                    $given[0].Matches[0].Groups[1].Value -ne $retired[0].Matches[0].Groups[1].Value -or
                    $given[1].Matches[0].Groups[1].Value -ne $retired[1].Matches[0].Groups[1].Value -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Delivery] PASS prior completion preserved the next assignment.' -Quiet) -or
                    @(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] Full payout players=2 items=1 money=13 XP=7').Count -ne 2) {
                    throw 'Expected two distinct NPC takes with one shared payout each.'
                }
            }
            Write-Host "PASS delivery payout $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_TRADE -eq '1' -and
            $env:RETUBED_COOP_TRIAL_TRADE_PARK -ne '1') {
            if (!$log -or $log.LastWriteTime -lt $started -or
                ($HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Trade] PASS loaded magazine, live chamber and suppressor preview' -Quiet)) -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Trade] PASS private stash sale' -Quiet) -or
                (!$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Trade] PASS reopened both accounts' -Quiet)) -or
                !(Select-String -LiteralPath "$($log.FullName).summary.txt" -Pattern '^exceptions: 0 ' -Quiet)) {
                throw "Missing clean trade verification in $log"
            }
            Write-Host "PASS party trade $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_FULL -eq '1') {
            if (!$log -or $log.LastWriteTime -lt $started -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS party extracted to Hub with full health and private stash' -Quiet)) {
                throw "Missing campaign completion in $log"
            }
            Write-Host "PASS campaign extraction $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_PAYOUT -in @('write','read','audit')) {
            $expected = "[Orders] PASS payout restart $env:RETUBED_COOP_TRIAL_PAYOUT"
            if (!$log -or $log.LastWriteTime -lt $started -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch $expected -Quiet)) {
                throw "Missing payout restart evidence in $log"
            }
            if ($env:RETUBED_COOP_TRIAL_PAYOUT -eq 'read') {
                $fixture = Get-Content -LiteralPath "$project/build/lab/PairHost/profiles/$Session/coop/slot-$CampaignSlot/trial-assignment.txt"
                if ($fixture.Count -ge 5 -and $fixture[4] -eq 'partial') {
                    $id,$target = ($fixture[3] -split ',')[0,1]
                    $task = "$($fixture[0])/$id"
                    $proof = if ($HostAddress) { "Guest wrist progress $task 1/$target" } else { "PASS contribution $task 1->2/$target" }
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) {
                        throw "Missing $proof in $log"
                    }
                    Write-Host $proof
                }
            }
            Write-Host "$expected $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $HostAddress -and $env:RETUBED_COOP_TRIAL_REJOIN -eq 'offline') {
            if (!$log -or $log.LastWriteTime -lt $started -or
                !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Rejoin] PASS offline host left guest in Hub with retry available.' -Quiet) -or
                (Select-String -LiteralPath $log.FullName -SimpleMatch '[Campaign] Loading host campaign' -Quiet)) {
                throw 'Guest did not stay in Hub when the host was offline.'
            }
            Write-Host "PASS offline host recovery $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_REJOIN -in @('write','read')) {
            if (!$log -or $log.LastWriteTime -lt $started) { throw 'Missing live return log.' }
            $required = if (!$HostAddress) {
                @('Keeping disconnected avatar in level.', 'Reconnected to standing avatar.', '[Rejoin] PASS live facility tracking resumed.')
            } elseif ($env:RETUBED_COOP_TRIAL_REJOIN -eq 'write') {
                @('[Rejoin] Saved guest return ticket.', '[Rejoin] PASS quitting original guest.')
            } else {
                @('Returned to last tracked position.', '[Rejoin] Restored guest position and health.', '[Rejoin] PASS preserved guest damage and eight drop receipts.', '[Rejoin] PASS live facility tracking resumed.')
            }
            if ($HostAddress -and $env:RETUBED_COOP_TRIAL_REJOIN -eq 'read' -and $env:RETUBED_COOP_TRIAL_COLD_RETURN -eq '1') {
                # GuestRestart compares the outcome to the measured host gap after both processes exit.
                $required[2] = '[Rejoin] PASS preserved guest damage and '
            } elseif ($HostAddress -and $env:RETUBED_COOP_TRIAL_REJOIN -eq 'read' -and $env:RETUBED_COOP_TRIAL_KEEP -eq '1') {
                $required[2] = '[Rejoin] PASS preserved guest damage and retained equipment.'
            } elseif ($HostAddress -and $env:RETUBED_COOP_TRIAL_REJOIN -eq 'read' -and ($env:RETUBED_COOP_TRIAL_REJOIN_STACKS -eq '1' -or $env:RETUBED_COOP_TRIAL_TRAVEL_HANDS -eq '1')) {
                $required[2] = '[Rejoin] PASS preserved guest damage and twelve drop receipts.'
            }
            if ($env:RETUBED_COOP_TRIAL_REJOIN_DOWN -eq '1') {
                if (!$HostAddress) { $required[1] = 'Reconnected to downed avatar.' }
                elseif ($env:RETUBED_COOP_TRIAL_REJOIN -eq 'read') { $required[2] = '[Rejoin] PASS downed return stage=1 owner=' }
            }
            foreach ($text in $required) {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $text -Quiet)) { throw "Missing $text in $log" }
            }
            Write-Host "PASS live return $($log.Name)"
            return
        }
        if ($Campaign -and $Pair -and $env:RETUBED_COOP_TRIAL_TRANSIT -in @('write','read')) {
            if (!$log -or $log.LastWriteTime -lt $started) { throw 'Missing transit log.' }
            $required = if ($env:RETUBED_COOP_TRIAL_TRANSIT -eq 'write') {
                @('[Transit] Saved ', '[Transit] PASS stopped at scoreboard before travel.')
            } else {
                @('[Transit] Resuming ', '[Transit] Supplied native player state before loading.',
                  '[Transit] Retired checkpoint after layout agreement.', 'PASS host respawn at 30 percent',
                  'PASS equipped chest rig pistol',
                  $(if ($env:RETUBED_COOP_TRIAL_CHAIN -eq '1') { 'PASS both hands and chest rig retained' } else { 'PASS right hand retained and left hip retrieved' }),
                  'PASS whole party reached next facility', 'PASS Hub capture')
            }
            if ($HostAddress -and $env:RETUBED_COOP_TRIAL_TRANSIT -eq 'read') {
                $required += '[Transit] PASS original guest rig and belt identities.'
            }
            foreach ($line in $required) {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $line -Quiet)) { throw "Missing $line" }
            }
            if ($env:RETUBED_COOP_TRIAL_UPLOAD -in 'write','read') {
                $owner = if ($HostAddress) { 'Guest item=M4A1' } else { 'Host item=M1911A1' }
                $marker = "[VendOS] PASS personal upload $env:RETUBED_COOP_TRIAL_TRANSIT role=$owner"
                if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $marker).Count -ne 1) {
                    throw "Missing unique $marker"
                }
                $side = if ($HostAddress) { 'Guest' } else { 'Host' }
                $disk = "[VendOS] PASS isolated native save $env:RETUBED_COOP_TRIAL_TRANSIT role=$side"
                if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $disk).Count -ne 1) {
                    throw "Missing unique $disk"
                }
                Write-Host $marker
            }
            Write-Host "PASS transit $env:RETUBED_COOP_TRIAL_TRANSIT $($log.Name)"
            return
        }
        if (!$log -or $log.LastWriteTime -lt $started -or !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS Hub capture' -Quiet)) {
            throw 'Missing Hub smoke-test confirmation. Inspect the lab logs.'
        }
        if ($Campaign) {
            $orders = Join-Path $profile "coop/slot-$CampaignSlot/WorkOrders.json.gz"
            if ($HostAddress) {
                if ($menu -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS guest read-only wrist detail.' -Quiet)) {
                    throw 'Guest wrist detail check missing.'
                }
                if (Test-Path -LiteralPath $orders) { throw 'Guest created a host work order file.' }
            } else {
                if ($env:RETUBED_COOP_TRIAL_REWARD -eq '1' -and
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS generated assignment replay and same-template repeat paid exactly twice.' -Quiet)) {
                    throw 'Missing generated assignment replay confirmation.'
                }
                if ($env:RETUBED_COOP_TRIAL_REWARD -eq '1' -and
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS restored procedural ID, counts and filters' -Quiet)) {
                    throw 'Missing procedural conditions reload confirmation.'
                }
                if ($env:RETUBED_COOP_TRIAL_REWARD -eq '1' -and
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS sequential native actions, partial reload and next unlock.' -Quiet)) {
                    throw 'Missing sequential objective proof.'
                }
                if (!(Test-Path -LiteralPath $orders)) { throw 'Host work order checkpoint missing.' }
                if ((Select-String -LiteralPath $log.FullName -Pattern 'Reopened co-op Hub|PASS sandbox return' -Quiet) -and
                    (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS native host work order checkpoint restored.' -Quiet) -or
                     !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS damaged checkpoint recovered with procedural receipts and quarantine.' -Quiet))) {
                    throw 'Host work order restore or backup recovery failed.'
                }
            }
        }
        $facilityTrial = $Campaign -and $env:RETUBED_COOP_TRIAL_SANDBOX -ne '1'
        if ($Campaign -and !$facilityTrial) {
            if (Select-String -LiteralPath $log.FullName -SimpleMatch 'at Footlong.ConfigurableRespawningBullseye.OnHit' -Quiet) {
                throw 'Native bullseye hit handler raised an exception.'
            }
            $map = if ($env:RETUBED_COOP_RANGE -eq 'small') { 'SceneDef_ChallengesRange' } else { 'Scene/ChallengesRangeLarge' }
            $control = if ($HostAddress) { '[Sandbox] Return requested via wrist menu' } else { '[Sandbox] PASS host station button' }
            foreach ($marker in $control, "[Sandbox] Loaded extref://footlong.base/$map catalog=", 'Sandbox player found.',
                '[Sandbox] PASS bay arrival', '[Sandbox] PASS same bay restart', '[Sandbox] PASS shared bullseye hit points=100', '[Sandbox] PASS lobby return',
                '[Sandbox] PASS running challenge clock and points', '[Sandbox] PASS failure, dismissal, standard and practical scores',
                '[Sandbox] PASS guest lifted equipped pistol', 'PASS sandbox return with unchanged account') {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $marker -Quiet)) { throw "Missing $marker" }
            }
            if ($env:RETUBED_COOP_RANGE -ne 'small') {
                if (!$HostAddress) {
                    $peer = Get-ChildItem "$project\build\lab\PairGuest\logs" -Filter 'player_*.log' |
                        Sort-Object LastWriteTime -Descending | Select-Object -First 1
                    if (!$peer -or $peer.LastWriteTime -lt $started) { throw 'Missing current guest log.' }
                }
                if ($env:RETUBED_COOP_TRIAL_SHARED_RANGE -eq '1') {
                    $proofs = @('[Sandbox] PASS shared guest score shots=2 outside=1')
                    if ($env:RETUBED_COOP_TRIAL_DUO -ceq "$Session") {
                        $proofs = @('[Duo] PASS result id=','[Duo] PASS idle id=')
                        if (!$HostAddress) {
                            & "$project/tests/VerifyRangeDuo.ps1" -Profile $Session -HostLog $log.FullName -GuestLog $peer.FullName
                        }
                    }
                    if (!$HostAddress) { $proofs += '[Sandbox] PASS shared guest inside and dry fire unchanged' }
                    foreach ($proof in $proofs) {
                        if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $proof).Count -ne 1) {
                            throw "Missing or repeated shared range result $proof"
                        }
                    }
                }
                $expectedA = 1
                if ($env:RETUBED_COOP_TRIAL_PENALTIES -eq '1') {
                    $expectedA = 0
                    if (!$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Sandbox] PASS first guest shot inside on no-shoot paper' -Quiet)) {
                        throw 'Missing in-bounds paper shot before the guest moved outside for steel.'
                    }
                    $penalty = Select-String -LiteralPath $log.FullName -Pattern '^\[Sandbox\] PASS guest no-shoot=1 outside=1 penalties=[1-9]\d* score=-?\d+$' |
                        Select-Object -Last 1
                    if (!$penalty -or (!$HostAddress -and !(Select-String -LiteralPath $peer.FullName -SimpleMatch $penalty.Line -Quiet))) {
                        throw 'Missing or inconsistent practical no-shoot and boundary penalties.'
                    }
                }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "[Sandbox] PASS practical guest shot A=$expectedA steel=1 shots=2" -Quiet)) {
                    throw 'Missing shared practical course shot and steel score.'
                }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Sandbox] PASS guest spinner hit and reset' -Quiet)) {
                    throw 'Missing guest spinner impact, movement or reset.'
                }
                if ($env:RETUBED_COOP_TRIAL_KIT -eq '1') {
                    $kitPatterns = @('^\[Sandbox\] Fixed kit layouts=\d+ empty=True$', '^\[Sandbox\] PASS fixed kits=\d+ preserved=[1-9]\d*$')
                    if ($env:RETUBED_COOP_TRIAL_KIT_RESTART -eq '1' -and $env:RETUBED_COOP_TRIAL_KIT_REVERSE -eq '1') {
                        if ($HostAddress) {
                            $kitPatterns += '^\[Sandbox\] Applied fixed kit 1 ', '^\[Sandbox\] Skipped fixed kit 2:',
                                '^\[Sandbox\] PASS same-course restart guest retained kit 1$'
                        } else {
                            $kitPatterns += '^\[Sandbox\] Skipped fixed kit 1:', '^\[Sandbox\] Applied fixed kit 2 ',
                                '^\[Sandbox\] Skipped fixed kit 3:',
                                '^\[Sandbox\] PASS same-course restart empty host received kit 2 dropped=2\+2$'
                            if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Sandbox] PASS same-course restart guest retained kit 1' -Quiet)) {
                                throw 'Guest did not retain the first kit during the reverse restart.'
                            }
                        }
                    } elseif ($env:RETUBED_COOP_TRIAL_KIT_RESTART -eq '1' -and $HostAddress) {
                        $kitPatterns += '^\[Sandbox\] Applied fixed kit 2 ', '^\[Sandbox\] Skipped fixed kit 3:',
                            '^\[Sandbox\] PASS same-course restart empty guest received kit 2$'
                    } else {
                        $kitPatterns += '^\[Sandbox\] Applied fixed kit 1 ', '^\[Sandbox\] Skipped fixed kit 2:'
                        if ($env:RETUBED_COOP_TRIAL_KIT_RESTART -eq '1') {
                            $kitPatterns += '^\[Sandbox\] PASS same-course restart host retained kit 1 dropped=[1-9]\d*\+2$'
                            if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Sandbox] PASS same-course restart empty guest received kit 2' -Quiet)) {
                                throw 'Guest did not recover the second kit.'
                            }
                        }
                    }
                    foreach ($pattern in $kitPatterns) {
                        if (!(Select-String -LiteralPath $log.FullName -Pattern $pattern -Quiet)) {
                            throw "Missing fixed kit evidence matching $pattern."
                        }
                    }
                }
                $layouts = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Sandbox\] Layout ' | ForEach-Object Line)
                if ($layouts.Count -ne 15 -or ($layouts | Sort-Object -Unique).Count -ne 15 -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Sandbox] PASS practical layouts=15' -Quiet)) {
                    throw 'Missing practical course layout checks.'
                }
                if (!$HostAddress) {
                    $guestLayouts = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[Sandbox\] Layout ' | ForEach-Object Line)
                    if (($layouts -join "`n") -cne ($guestLayouts -join "`n")) {
                        throw 'Host and guest disagree about practical course objects.'
                    }
                }
                foreach ($device in 'gun', 'magazine', 'vending', 'round batch') {
                    $line = Select-String -LiteralPath $log.FullName -SimpleMatch "[Sandbox] PASS guest $device spawner" |
                        Select-Object -Last 1
                    if (!$line -or $line.Line -notmatch ' ids=\d+(,\d+)*$') { throw "Missing guest $device item IDs." }
                    if (!$HostAddress -and !(Select-String -LiteralPath $peer.FullName -SimpleMatch $line.Line -Quiet)) {
                        throw "Peers disagree about $device item IDs."
                    }
                }
            }
            Write-Host 'PASS sandbox travel and Hub return'
        }
        if ($Bank -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS transferred coin, private balance and single shared payout' -Quiet)) {
            throw 'Missing ATM verification.'
        }
        if ($facilityTrial -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS campaign layout agreement and facility tracking' -Quiet)) {
            throw 'Missing facility tracking evidence.'
        }
        if ($facilityTrial -and !($ThirdObserver -and $role -ceq 'Observer') -and
            !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS locked press rejected and unlocked door=' -Quiet)) {
            throw 'Missing campaign door interaction confirmation.'
        }
        if ($facilityTrial -and $env:RETUBED_COOP_TRIAL_DRONE -eq '1') {
            $marker = if ($HostAddress) { 'guest removed native hostile and followed and retired passive drone.' } else { 'host moved and retired native hostile drone.' }
            if (@(Select-String -LiteralPath $log.FullName -SimpleMatch "[Drone] PASS $marker").Count -ne 1) {
                throw "Missing drone proof for $marker"
            }
            if ($env:RETUBED_COOP_TRIAL_DRONE_FIRE -eq '1') {
                $proof = if ($HostAddress) { '[Drone] PASS guest fired one native pistol shot and received host acknowledgement.' }
                    else { '[Drone] PASS host native guest projectile damaged drone 1 by ' }
                if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $proof).Count -ne 1) {
                    throw "Missing unique $proof"
                }
            }
        }
        if ($facilityTrial -and $env:RETUBED_COOP_TRIAL_WORLD -eq '1' -and !($ThirdObserver -and $role -ceq 'Observer')) {
            $proof = if ($HostAddress) { '[World] PASS guest alarm and storms ended' } else { '[World] PASS host complete' }
            if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $proof).Count -ne 1) { throw "Missing unique $proof" }
        }
        if ($facilityTrial -and $env:RETUBED_COOP_TRIAL_TWO_BUTTONS -eq '1') {
            $fixture = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Campaign\] Two-button fixture door=(\d+) neighbor=0 control=1$')
            if ($fixture.Count -ne 1) { throw 'Missing two-button fixture.' }
            $door = $fixture[0].Matches[0].Groups[1].Value
            $proofs = if ($HostAddress) {
                "[Campaign] Guest selected door $door control=1 action=Toggle controls=2"
            } else {
                "[Campaign] Host accepted guest door press $door control=1 action=Toggle"
                "[Campaign] PASS exact control door=$door control=1 calls=1 neighbor=0 rejected=1"
            }
            foreach ($proof in $proofs) {
                if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $proof).Count -ne 1) {
                    throw "Missing or repeated door evidence $proof"
                }
            }
        }
        if ($facilityTrial -and !$HostAddress) {
            $peer = Get-ChildItem "$project\build\lab\PairGuest\logs" -Filter 'player_*.log' |
                Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($env:RETUBED_COOP_TRIAL_GIVE -eq '1') {
                $given = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Delivery\] PASS host credited guest and NPC consumed shared offer (\d+)$')
                $retired = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[Delivery\] PASS guest retired shared offer (\d+)$')
                if ($given.Count -ne 1 -or $retired.Count -ne 1 -or
                    $given[0].Matches[0].Groups[1].Value -ne $retired[0].Matches[0].Groups[1].Value -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Delivery] PASS rejected tucked hand, locked objective and wrong item.' -Quiet) -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS isolated guest contributor Give' -Quiet)) {
                    throw 'Expected one matching guest handoff, NPC consumption and guest task credit.'
                }
            }
            if ($env:RETUBED_COOP_TRIAL_DIFFICULTY -eq '1') {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Difficulty] PASS host changed all three settings.' -Quiet)) {
                    throw 'Missing host difficulty change.'
                }
                foreach ($proof in 'live update, three locked sliders and unchanged guest preferences.',
                    'host values in facility.', 'guest solo difficulty restored.') {
                    if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch "[Difficulty] PASS $proof" -Quiet)) {
                        throw "Missing guest difficulty check for $proof"
                    }
                }
            }
            if ($env:RETUBED_COOP_TRIAL_GREETING -eq '1') {
                $greeted = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[Orders\] Guest greeted (.+)$')
                $credited = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Orders\] PASS guest discovery objective (.+)$')
                if ($greeted.Count -ne 1 -or $credited.Count -ne 1 -or
                    $greeted[0].Matches[0].Groups[1].Value -cne $credited[0].Matches[0].Groups[1].Value) {
                    throw 'Missing unique guest greeting and matching host objective.'
                }
            }
            if ($env:RETUBED_COOP_TRIAL_ASSIGNMENT -cin '1','story') {
                if ($env:RETUBED_COOP_TRIAL_GREETING -ne '1') { throw 'Assignment trials require the greeting trial.' }
                $selected = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[Orders\] Guest selected assignment (.+)$')
                $created = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Orders\] PASS host accepted guest assignment (.+)$')
                if ($selected.Count -ne 1 -or $created.Count -ne 1 -or
                    $selected[0].Matches[0].Groups[1].Value -cne $created[0].Matches[0].Groups[1].Value -or
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Orders] PASS guest received shared NPC assignment without a local copy.' -Quiet)) {
                    throw 'Guest assignment, host creation and shared wrist list disagree.'
                }
                $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($orders), [IO.Compression.CompressionMode]::Decompress)
                try {
                    $reader = [IO.StreamReader]::new($stream)
                    try { $saved = ($reader.ReadToEnd() | ConvertFrom-Json).Data }
                    finally { $reader.Dispose() }
                } finally { $stream.Dispose() }
                if ($env:RETUBED_COOP_TRIAL_ASSIGNMENT -ceq 'story') {
                    if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Orders] PASS guest saw host story despite empty local offers.' -Quiet)) {
                        throw 'Missing proof that guest story offers followed the host campaign.'
                    }
                    $later = @(Select-String -LiteralPath $log.FullName -Pattern '^\[Orders\] PASS rejected later story (.+)$')
                    if (@($saved.RunningWorkOrdersRefs | Where-Object { $_ -ceq $created[0].Matches[0].Groups[1].Value }).Count -ne 1 -or
                        $later.Count -ne 1 -or $saved.RunningWorkOrdersRefs -contains $later[0].Matches[0].Groups[1].Value) {
                        throw 'Expected only the available story assignment to be added.'
                    }
                } elseif (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS host preview matched, unknown and consumed offers refused.' -Quiet) -or
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Orders] PASS procedural dialogue preview matched the shared task and reward.' -Quiet)) {
                    throw 'Missing comparison of the procedural preview against the accepted work order.'
                } elseif (@($saved.TransientWorkOrdersProcTemplate | Where-Object {
                    $_.template -ceq $created[0].Matches[0].Groups[1].Value -and
                    $_.identity -ceq $credited[0].Matches[0].Groups[1].Value
                }).Count -ne 1) { throw 'Expected one saved assignment for the greeted NPC and selected template.' }
            }
            if ($env:RETUBED_COOP_TRIAL_ACTOR -eq '1') {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS shared grip, movement and native health constraints together.' -Quiet)) {
                    throw 'Missing combined guest grip and movement check.'
                }
                foreach ($proof in 'guest Visit area transitions, stale tracking and reconnect.', 'missing and retired guests cannot relay task events.', 'incomplete newer outfit blocks both equipment conditions.') {
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "[Orders] PASS $proof" -Quiet)) {
                        throw "Missing contributor check for $proof"
                    }
                }
                foreach ($kind in 'health','status','area','movement','equipment','hand') {
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "[Orders] PASS kill $kind constraints" -Quiet)) {
                        throw "Missing $kind check for guest kill attribution."
                    }
                }
            }
            $chipCase = $env:RETUBED_COOP_TRIAL_PARTY_CHIPS
            if ($chipCase -in 'both','new','repeat','off','xp') {
                $repeat = $chipCase -in 'both','repeat'
                $filtered = $chipCase -in 'both','new','xp'
                $expected = $null
                foreach ($file in $log,$peer) {
                    $trace = Get-Content -LiteralPath $file.FullName
                    $stock = @($trace -cmatch '^\[FieldVendos\] role=(Host|Guest) stage=0 station=' -replace 'role=(Host|Guest) ', '') -join "`n"
                    $filterPass = @($trace -cmatch '^\[Blueprints\] PASS host-only, guest-only and unknown eligible, shared excluded, personal uploads separate\.$')
                    if ($chipCase -eq 'xp') {
                        # Players intentionally have different XP. Compare actual sockets and stock.
                        $xp = if ($file.FullName -eq $log.FullName) { 750 } else { 3750 }
                        if (!$stock.Contains(" cachedXP=$xp ")) { throw "Missing XP fixture $xp in $($file.Name)" }
                        $stock = $stock -replace ' cachedXP=\d+ xpItems=\d+', ''
                        $filterPass = @($trace -cmatch '^\[Blueprints\] PASS XP shared=[1-9]\d* guestOnly=[1-9]\d*$')
                    }
                    if (!$stock -or ($null -ne $expected -and $stock -cne $expected) -or
                        !$stock.Contains(' stock=[') -or ($filtered -ne ($filterPass.Count -gt 0)) -or
                        !($trace -cmatch "^\[Blueprints\] PASS case=$chipCase generated=\d+ second=$repeat locked=$(!$repeat)$") -or
                        ($chipCase -eq 'both' -and (!$stock.Contains('/Trapdoor1884') -or !$stock.Contains('/Round_45_70Govt_LRNFP'))) -or
                        ($chipCase -eq 'new' -and $stock.Contains('/Trapdoor1884'))) {
                        throw "Blueprint stock or socket failure for $chipCase in $($file.Name)"
                    }
                    $expected = $stock
                }
                Write-Host "PASS matching blueprint stock and chip locks $chipCase"
            }
            $kitCase = $env:RETUBED_COOP_TRIAL_LOADOUT
            if ($kitCase -in '1','short','default','lost') {
                $hostKit = Get-Content -LiteralPath $log.FullName -Raw
                $guestKit = Get-Content -LiteralPath $peer.FullName -Raw
                if (!$hostKit.Contains('PASS paid campaign start and unchanged solo balance') -or
                    !$guestKit.Contains('Guest selector opened with FLoadout_0_Scavenger')) {
                    throw 'Missing host wallet or guest selector verification.'
                }
                $picked = $guestKit.Contains('Selected FLoadout_3_Noisemaker locally.')
                if ($kitCase -eq '1') {
                    if (!$picked -or [regex]::Matches($hostKit,'\[Loadout\] Guest entered with paid kit [A-F0-9]{8}\. Balance=0\b').Count -ne 1 -or
                        !$guestKit.Contains('PASS guest reserved 2000 of 2000 for FLoadout_3_Noisemaker') -or
                        $guestKit -notmatch 'PASS guest started with [1-9][0-9]* items of FLoadout_3_Noisemaker') {
                        throw 'Guest paid kit verification failed.'
                    }
                } elseif ($kitCase -eq 'lost') {
                    $accounts = @(Get-ChildItem -LiteralPath "$project/build/lab/PairHost/profiles/$Session/coop/slot-$CampaignSlot/guests" -Filter '*.account' -File)
                    if (!$picked -or $accounts.Count -ne 1 -or [BitConverter]::ToInt32([IO.File]::ReadAllBytes($accounts[0].FullName),20) -ne 2000 -or
                        $hostKit -notmatch 'PASS lost approvals=\d+ guest balance=2000' -or
                        $hostKit -match '\[Loadout\] Guest entered with paid kit ' -or
                        !$guestKit.Contains('PASS unanswered purchase fell back to Scavenger.') -or
                        $guestKit -notmatch 'PASS guest started with [1-9][0-9]* items of FLoadout_0_Scavenger') {
                        throw 'Missing fallback or saved balance after unanswered kit purchase.'
                    }
                    Write-Host 'PASS unanswered kit fallback and unchanged saved guest balance'
                } elseif ($picked -ne ($kitCase -eq 'short') -or
                    ($picked -and !$guestKit.Contains('Cannot pay 2000')) -or
                    $hostKit -match '\[Loadout\] Guest entered with paid kit ' -or
                    $guestKit -notmatch 'PASS guest started with [1-9][0-9]* items of FLoadout_0_Scavenger') {
                    throw 'Guest Scavenger fallback verification failed.'
                }
            }
            if ($env:RETUBED_COOP_TRIAL_EFFECTS -eq '1' -and
                (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS physical hammer hit strength=' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS thrown hammer hit strength=' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS host pickup and drop cleared thrower' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest hammer attribution and impulse=3' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'Verified guest strength=3 recoil=0.5' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'Verified guest strength=0 recoil=0 throw=8' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'Verified guest damage x4 ' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'Verified guest damage x1 ' -Quiet))) {
                throw 'Missing guest Muscle Meat, melee, Quad Damage or Cleanse verification.'
            }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS native host extraction and saved wallet=40' -Quiet)) {
                throw 'Missing host save reload confirmation.'
            }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'Host started through native campaign menu.' -Quiet)) {
                throw 'Missing native host campaign start.'
            }
            foreach ($path in @($log.FullName, $peer.FullName)) {
                if (!(Select-String -LiteralPath $path -SimpleMatch 'PASS private deposit' -Quiet) -or
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS shared redraw=' -Quiet)) {
                    throw "Incomplete stash round trip in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_HEAL -in '1','mouth' -and
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS guest capsule consumed once and native host healing persisted' -Quiet)) {
                    throw "Health capsule trial failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_EFFECTS -eq '1' -and
                    (!(Select-String -LiteralPath $path -SimpleMatch 'Verified pistol shots=2 rounds=3 chamber=Live' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'Verified pistol shots=3 rounds=2 chamber=Live' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS shared Slowmo and normal time restored' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS native host Slowmo and normal time restored' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS guest ghost, shield, gravity, quad damage, infinite ammo and cleanse' -Quiet))) {
                    throw "Capsule effects trial failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_GUNS -eq '1' -and
                    !(Select-String -LiteralPath $path -SimpleMatch '[Guns] PASS guest worked ' -Quiet)) {
                    throw "Manual gun trial failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_GUNS -in 'packs','handover','together','grip','gear','knock','voice' -and !(Select-String -LiteralPath $path -SimpleMatch '[Hand] PASS ' -Quiet)) {
                    throw "Pack trial failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_CARD -eq '1' -and
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS guest keycard rejected then accepted once' -Quiet)) {
                    throw "Keycard trial failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_COIN_LOCK -eq '1' -and
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS two guest payments and one unlock' -Quiet)) {
                    throw "Coin lock payment failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_REWARD -eq '1' -and
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS shared task payout and private stash.' -Quiet)) {
                    throw 'Missing shared task payout confirmation.'
                }
                if ($env:RETUBED_COOP_TRIAL_HUB_EXIT -eq '1' -and
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS party extracted to Hub with full health and private stash' -Quiet)) {
                    throw "Party extraction failed in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_WIPE -eq '1' -and
                    !(Select-String -LiteralPath $path -SimpleMatch 'PASS squad wipe returned party to Hub with full health and private stash' -Quiet)) {
                    throw "Wipe failed to restore party in $path"
                }
                if ($env:RETUBED_COOP_TRIAL_NEXT -eq '1' -and
                    (!(Select-String -LiteralPath $path -SimpleMatch 'PASS host respawn at 30 percent' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS whole party reached next facility' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS equipped chest rig pistol' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS loaded pistol with magazine and suppressor' -Quiet) -or
                     !(Select-String -LiteralPath $path -SimpleMatch 'PASS right hand retained and left hip retrieved' -Quiet))) {
                    throw "Incomplete stage transition in $path"
                }
            }
            if ($env:RETUBED_COOP_TRIAL_HEAL -in '1','mouth') {
                $heal = @(Select-String -LiteralPath $log.FullName -SimpleMatch '[Healing] Guest used capsule id=')
                $trigger = $env:RETUBED_COOP_TRIAL_HEAL -eq '1'
                if ($heal.Count -ne 1 -or !$heal[0].Line.EndsWith("trigger=$trigger")) {
                    throw 'Expected one use by the selected capsule input.'
                }
            }
            if ($env:RETUBED_COOP_TRIAL_HUB_EXIT -eq '1' -or $env:RETUBED_COOP_TRIAL_WIPE -eq '1') {
                & "$project/tests/VerifyRunHistory.ps1" -Session $Session -HostLog $log.FullName -CampaignSlot $CampaignSlot -Wipe:($env:RETUBED_COOP_TRIAL_WIPE -eq '1')
            }
            if ($env:RETUBED_COOP_TRIAL_NEXT -eq '1') {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Campaign] PASS locked exit rejected for host and guest.' -Quiet)) {
                    throw 'Missing locked next-level handle verification.'
                }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Campaign] PASS downed host cannot use unlocked exit.' -Quiet)) {
                    throw 'Missing downed host exit rejection.'
                }
                if ($env:RETUBED_COOP_TRIAL_ALTERNATE -eq '1') {
                    $pattern = '^\[Campaign\] PASS alternate route \d+/\d+ .+'
                    $hostRoute = @(Select-String -LiteralPath $log.FullName -Pattern $pattern)
                    $guestRoute = @(Select-String -LiteralPath $peer.FullName -Pattern $pattern)
                    if ($hostRoute.Count -ne 1 -or $guestRoute.Count -ne 1 -or $hostRoute[0].Line -cne $guestRoute[0].Line) {
                        throw 'Missing or mismatched alternate route.'
                    }
                    Write-Host $hostRoute[0].Line
                }
                $checks = @(Select-String -LiteralPath $log.FullName -SimpleMatch '[Carry] PASS durable travel checkpoint count=')
                $debits = @(Select-String -LiteralPath $log.FullName -SimpleMatch '[Carry] PASS durable travel debit')
                $chain = $env:RETUBED_COOP_TRIAL_CHAIN -eq '1'
                $steps = if ($chain) { 2 } else { 1 }
                if ($checks.Count -ne (1 + $steps) -or !$checks[0].Line.EndsWith('count=1') -or
                    @($checks | Where-Object { $_.Line.EndsWith('count=3') }).Count -ne $steps -or
                    $debits.Count -ne (1 + 3 * $steps)) {
                    throw 'Incomplete guest travel checkpoint or recovery debit.'
                }
                $moves = Select-String -LiteralPath $log.FullName -Pattern '^\[Carry\] (Saved|Restored) (Right|LeftHip|Left|13) content=(\d+) parts=(\d+)'
                if ($chain) {
                    foreach ($path in @($log.FullName, $peer.FullName)) {
                        foreach ($marker in @('PASS whole party reached next facility step=1 ', 'PASS whole party reached next facility step=2 ',
                            'PASS both hands and chest rig retained', 'PASS party extracted to Hub with full health and private stash')) {
                            if (@(Select-String -LiteralPath $path -SimpleMatch $marker).Count -ne 1) {
                                throw "Missing or duplicated $marker in $path"
                            }
                        }
                    }
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'Host pulled second next-level handle.' -Quiet) -or
                        !(Select-String -LiteralPath $peer.FullName -SimpleMatch 'Guest pulled Hub handle.' -Quiet)) {
                        throw 'Missing second host pull or guest extraction.'
                    }
                }
                foreach ($slot in @('Right','LeftHip','Left','13')) {
                    $expected = switch ($slot) { 'Right' { 1 + $steps } 'LeftHip' { 1 } 'Left' { $steps - 1 } '13' { $steps } }
                    $saved = @($moves | Where-Object { $_.Line.Contains("Saved $slot ") })
                    $restored = @($moves | Where-Object { $_.Line.Contains("Restored $slot ") })
                    if ($saved.Count -ne $expected -or $restored.Count -ne $expected) {
                        throw "Missing or duplicated guest gear in $slot."
                    }
                    for ($i = 0; $i -lt $expected; $i++) {
                        if ($saved[$i].Line.Replace('Saved','Restored') -ne $restored[$i].Line -or
                            $saved[$i].LineNumber -ge $restored[$i].LineNumber) {
                            throw "Changed gear during travel in $slot."
                        }
                    }
                    if ($chain -and $slot -eq 'LeftHip') { $drawn = $restored[0].Line.Replace('Restored LeftHip ', 'Saved Left ') }
                    if ($chain -and $slot -eq 'Left' -and $saved[0].Line -ne $drawn) { throw 'Hip item changed after draw.' }
                    if ($expected -gt 1 -and @($saved.Line | Select-Object -Unique).Count -ne 1) { throw "Gear changed in $slot." }
                    if ($slot -eq 'Right' -and ($saved[0].Line -ne $saved[1].Line -or !$saved[0].Line.Contains('parts=3 instance=') -or
                        !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Carry] Reused original guest pistol' -Quiet))) {
                        throw 'Guest pistol changed between transitions.'
                    }
                }
                Write-Host 'PASS guest equipment travel from Hub and through next-level handle'
            }
            if ($menu) {
                if ($env:RETUBED_COOP_TRIAL_PRIVATE -eq '1' -and
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Hub] Private unicast room joined.').Count -ne 2) {
                    throw 'Private station join or reconnect failed.'
                }
                $expectedSpawns = if ($env:RETUBED_COOP_TRIAL_CHAIN -eq '1' -or $env:RETUBED_COOP_TRIAL_WIPE -eq '1' -or $env:RETUBED_COOP_TRIAL_HUB_EXIT -eq '1') { 3 } else { 2 }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'Hosting from respawner station.' -Quiet) -or
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch 'PASS guest rejoined with original stash.' -Quiet) -or
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch 'PASS guest emerged from central respawner.').Count -ne $expectedSpawns) {
                    throw 'Station join, respawn or reconnect failed.'
                }
                Write-Host 'PASS station host, guest spawn, disconnect and rejoin'
            }
            if ($env:RETUBED_COOP_TRIAL_STORE -in '1','handheld') {
                $sale = 'PASS checkout box=\d+ product=\d+ item=\d+ price=[1-9]\d*'
                $hostSale = @(Select-String -LiteralPath $log.FullName -Pattern $sale)
                $guestSale = @(Select-String -LiteralPath $peer.FullName -Pattern $sale)
                if ($hostSale.Count -ne 1 -or $guestSale.Count -ne 1 -or
                    $hostSale[0].Matches[0].Value -ne $guestSale[0].Matches[0].Value -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS insufficient funds rejected' -Quiet) -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS fresh scan after interrupted checkout' -Quiet) -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Store] PASS uncollected sale restored once before pickup.' -Quiet) -or
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Store] PASS reload rule=' -Quiet) -or
                    (Select-String -LiteralPath $log.FullName,$peer.FullName -Pattern 'at Footlong\.StoreCheckOut\.IsScanningBarCode' -Quiet) -or
                    ($env:RETUBED_COOP_TRIAL_STORE -eq 'handheld' -and
                     !(Select-String -LiteralPath $peer.FullName -SimpleMatch 'Handheld requested=True' -Quiet))) {
                    throw 'Missing or mismatched co-op store purchase.'
                }
                if (($env:RETUBED_COOP_TRIAL_HUB_EXIT -eq '1' -or $env:RETUBED_COOP_TRIAL_WIPE -eq '1') -and
                    !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Store] PASS Hub return extracted=' -Quiet)) {
                    throw 'Missing co-op shop restock check on Hub return.'
                }
                Write-Host $hostSale[0].Matches[0].Value
            }
            $loaded = 'PASS loadout views=([0-9,]+)'
            $hostItems = Select-String -LiteralPath $log.FullName -Pattern $loaded | Select-Object -Last 1
            $guestItems = Select-String -LiteralPath $peer.FullName -Pattern $loaded | Select-Object -Last 1
            if (!$hostItems -or !$guestItems -or $hostItems.Matches[0].Groups[1].Value -ne $guestItems.Matches[0].Groups[1].Value) {
                throw 'Shared Hub items diverged.'
            }
            Write-Host "PASS matching Hub withdrawals $($hostItems.Matches[0].Groups[1].Value)"
            $actors = 'PASS facility actors replicated=([1-9][0-9]*) guestCopiesRemoved=([0-9]+)'
            $sent = Select-String -LiteralPath $log.FullName -Pattern $actors | Select-Object -Last 1
            $seen = Select-String -LiteralPath $peer.FullName -Pattern $actors | Select-Object -Last 1
            if (!$sent -or !$seen -or $peer.LastWriteTime -lt $started -or
                $seen.Matches[0].Groups[2].Value -eq '0' -or
                $sent.Matches[0].Groups[1].Value -ne $seen.Matches[0].Groups[1].Value) {
                throw 'Facility enemy replication counts did not converge.'
            }
            if ($env:RETUBED_COOP_TRIAL_CROWD -eq '1' -and [int]$seen.Matches[0].Groups[1].Value -lt 40) {
                throw 'Fewer than 40 native actors reached the guest.'
            }
            $loot = 'PASS generated pickup storage retrieval and release (id=\d+ content=\d+ epoch=\d+)'
            $body = Select-String -LiteralPath $log.FullName -Pattern $loot | Select-Object -Last 1
            $view = Select-String -LiteralPath $peer.FullName -Pattern $loot | Select-Object -Last 1
            if (!$body -or !$view -or $body.Matches[0].Groups[1].Value -ne $view.Matches[0].Groups[1].Value) {
                throw 'Generated loot ownership diverged.'
            }
            $recycle = 'PASS shared recycle (id=\d+ content=\d+ metal=[1-9]\d*)'
            $credited = Select-String -LiteralPath $log.FullName -Pattern $recycle | Select-Object -Last 1
            $displayed = Select-String -LiteralPath $peer.FullName -Pattern $recycle | Select-Object -Last 1
            if (!$credited -or !$displayed -or $credited.Matches[0].Groups[1].Value -ne $displayed.Matches[0].Groups[1].Value) {
                throw 'Recycler output and balances diverged.'
            }
            $pickup = 'PASS guest lifted host-dispensed public pack (id=\d+ metal=0)$'
            $actual = Select-String -LiteralPath $log.FullName -Pattern $pickup | Select-Object -Last 1
            $remote = Select-String -LiteralPath $peer.FullName -Pattern $pickup | Select-Object -Last 1
            if (!$actual -or !$remote -or $actual.Matches[0].Groups[1].Value -ne $remote.Matches[0].Groups[1].Value) {
                throw 'Public dispenser pickup or final balance diverged.'
            }
            $packId = ($actual.Matches[0].Groups[1].Value -split ' ')[0]
            if ($env:RETUBED_COOP_TRIAL_MAG_GRID -eq '1') {
                $saved = Select-String -LiteralPath $peer.FullName -Pattern 'PASS saved magazine (id=\d+) rounds=3' | Select-Object -Last 1
                if (!$saved) { throw 'Missing saved magazine confirmation.' }
                $packId = $saved.Matches[0].Groups[1].Value
            }
            if ($env:RETUBED_COOP_TRIAL_GUN_GRID -eq '1') {
                $saved = Select-String -LiteralPath $peer.FullName -Pattern 'PASS saved pistol (id=\d+) parts=3' | Select-Object -Last 1
                if (!$saved) { throw 'Missing saved pistol confirmation.' }
                if ($env:RETUBED_COOP_TRIAL_GRID_GUARD -eq '1') {
                    $key = $saved.Matches[0].Groups[1].Value
                    $proof = @(
                        "[Tube] PASS guarded pistol $key blocked fire with live chamber and zero Shoot events."
                        "[Tube] PASS guarded pistol $key refused magazine and attachment swaps both ways."
                        "[Tube] PASS shared grid withdrawal $key"
                        "[Tube] PASS recovered guarded pistol $key unchanged after withdrawal."
                    )
                    $events = @(Get-Content -LiteralPath $peer.FullName | Where-Object { $_ -cin $proof })
                    if ($events.Count -ne 4 -or (Compare-Object $proof $events -CaseSensitive -SyncWindow 0)) {
                        throw 'Missing guest preview isolation and unchanged withdrawal proof.'
                    }
                }
                $packId = $saved.Matches[0].Groups[1].Value
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "PASS reopened guest pistol $packId parts=3" -Quiet)) {
                    throw 'Guest account pistol did not survive reload.'
                }
            }
            if ($env:RETUBED_COOP_TRIAL_RECALL -eq '1' -and
                (!(Select-String -LiteralPath $log.FullName -SimpleMatch '[Tube] PASS recalled original restored.' -Quiet) -or
                 !(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Tube] PASS recalled preview removed without extraction.' -Quiet))) {
                throw 'Missing host original or guest preview cleanup after recall.'
            }
            if ($env:RETUBED_COOP_TRIAL_DISCONNECT -eq '1') {
                if (@(Select-String -LiteralPath $log.FullName -SimpleMatch '[Disconnect] Dropped wearable slot=0 ').Count -ne 1 -or
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] PASS removed original guest headwear.').Count -ne 1) {
                    throw 'Expected one physical headwear drop and one guest removal.'
                }
                if (@(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] Cleared guest backpack grids.').Count -ne 1 -or
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] PASS removed guest backpack magazine.').Count -ne 1) {
                    throw 'Expected one guest backpack and magazine cleanup.'
                }
                foreach ($expected in @('Dropped wearable slot=4 ', 'Restored personal M1911A1_7rd_Magazine seed=-?\d+ chamber= rounds=2 ',
                        'Dropped wearable slot=2 item=OperatorLightRig ', 'Dropped wearable slot=3 item=Belt_Tac_Rookie ',
                        'Restored personal M1911A1_7rd_Magazine seed=-?\d+ chamber= rounds=5 ')) {
                    if (@(Select-String -LiteralPath $log.FullName -Pattern $expected).Count -ne 1) { throw "Missing unique rig drop $expected" }
                }
                if (@(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] Cleared guest carrier ').Count -ne 2) {
                    throw 'Expected two guest carrier removals.'
                }
                $loot = @(Select-String -LiteralPath $peer.FullName -Pattern '\[Disconnect\] Pack loot (\S+) seed=(-?\d+) components=0 simple=True')
                if ($loot.Count -ne 1) { throw 'Missing stateless backpack item.' }
                $lootIdentity = "Restored personal $($loot[0].Matches[0].Groups[1].Value) seed=$($loot[0].Matches[0].Groups[2].Value) "
                if (@(Select-String -LiteralPath $log.FullName -SimpleMatch $lootIdentity).Count -ne 1 -or
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] PASS removed guest backpack loot.').Count -ne 1) {
                    throw 'Expected one matching mixed backpack drop and one guest cleanup.'
                }
                $offline = @(Select-String -LiteralPath $peer.FullName -Pattern '\[Disconnect\] Added offline loot seed=(-?\d+)')
                if ($offline.Count -ne 1 -or
                    (Select-String -LiteralPath $log.FullName -SimpleMatch "Restored personal MetalContainer_Small seed=$($offline[0].Matches[0].Groups[1].Value) " -Quiet) -or
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] PASS retained offline loot and released pack tether.' -Quiet)) {
                    throw 'Offline backpack addition lost or duplicated.'
                }
                if ($env:RETUBED_COOP_TRIAL_HARNESS -eq '1') {
                    foreach ($proof in 'tethered hat, chest, belt and pistol.', 'released pistol tether.', 'released wearable tethers.') {
                        if (@(Select-String -LiteralPath $peer.FullName -SimpleMatch "[Disconnect] PASS $proof").Count -ne 1) {
                            throw "Missing or repeated tether check $proof"
                        }
                    }
                }
                if ($env:RETUBED_COOP_TRIAL_STACK_REMAINDER -eq '1' -or $env:RETUBED_COOP_TRIAL_STACK -eq '1' -or $env:RETUBED_COOP_TRIAL_POCKET_STACK -eq '1' -or $env:RETUBED_COOP_TRIAL_HAND_STACK -eq '1') {
                    $coins = @(Select-String -LiteralPath $peer.FullName -Pattern '^\[Stack\] (\S+) seed=(-?\d+) offline=(True|False) simple=True')
                    $extra = $env:RETUBED_COOP_TRIAL_STACK_REMAINDER -eq '1'
                    $retained = if ($extra) { '[Stack] PASS retained only the two offline coins in one stack' } else { '[Stack] PASS retained only the offline coin.' }
                    if ($coins.Count -ne (3 + [int]$extra) -or
                        !(Select-String -LiteralPath $peer.FullName -SimpleMatch $retained -Quiet)) {
                        throw 'Incomplete native stack recovery.'
                    }
                    $seenSeeds = @{}
                    for ($i = 0; $i -lt $coins.Count; $i++) {
                        $groups = $coins[$i].Matches[0].Groups
                        $seed = $groups[2].Value
                        $label = "Restored personal $($groups[1].Value) seed=$seed "
                        $expected = if ($i -lt 2) { 1 } else { 0 }
                        if ($seenSeeds.ContainsKey($seed) -or [bool]::Parse($groups[3].Value) -ne ($i -ge 2) -or
                            @(Select-String -LiteralPath $log.FullName -SimpleMatch $label).Count -ne $expected) {
                            throw "Wrong stacked item transfer for $seed"
                        }
                        $seenSeeds[$seed] = $true
                    }
                    Write-Host "PASS two distinct stack drops and $($coins.Count-2) offline additions retained"
                }
                $swaps = @{
                    MAG_SWAP = 'removed original three-round magazine and kept same-seed one-round replacement.'
                    ATTACHMENT_SWAP = 'removed original suppressor and kept same-seed offline replacement.'
                }
                foreach ($swap in $swaps.Keys) {
                    if ([Environment]::GetEnvironmentVariable("RETUBED_COOP_TRIAL_$swap") -eq '1' -and
                        @(Select-String -LiteralPath $peer.FullName -SimpleMatch "[Disconnect] PASS $($swaps[$swap])").Count -ne 1) {
                        throw "Missing or repeated offline swap check $swap"
                    }
                }
                $drawMode = $env:RETUBED_COOP_TRIAL_DRAW_TETHER
                if ($drawMode -in '1','Left','Both','Swap') {
                    $index = if ($drawMode -in '1','Swap') { 25 } else { 24 }
                    if ($drawMode -eq 'Swap' -and
                        !(Select-String -LiteralPath $peer.FullName -SimpleMatch 'PASS moved tethered pistol from right to left while offline.' -Quiet)) {
                        throw 'Missing offline pistol transfer.'
                    }
                    if ($drawMode -in 'Left','Swap') {
                        $newHand = @(Select-String -LiteralPath $peer.FullName -Pattern '\[Disconnect\] Offline hand seed=(-?\d+)')
                        if ($newHand.Count -ne 1 -or
                            (Select-String -LiteralPath $log.FullName -SimpleMatch "Restored personal MetalContainer_Small seed=$($newHand[0].Matches[0].Groups[1].Value) " -Quiet) -or
                            !(Select-String -LiteralPath $peer.FullName -SimpleMatch 'PASS right hand kept offline pickup after left pistol removal.' -Quiet)) {
                            throw 'Offline hand pickup lost or duplicated.'
                        }
                    }
                    $grips = "Released drawn grips left=$($drawMode -ne '1') right=$($drawMode -in '1','Both')"
                    if (@(Select-String -LiteralPath $peer.FullName -SimpleMatch "[Disconnect] $grips").Count -ne 1) {
                        throw "Missing $grips"
                    }
                    foreach ($proof in "drawn tether mode=$drawMode index=$index", 'released drawn pistol from hand.') {
                        if (@(Select-String -LiteralPath $peer.FullName -SimpleMatch "[Disconnect] PASS $proof").Count -ne 1) {
                            throw "Missing or repeated drawn tether check $proof"
                        }
                    }
                }
                if ($env:RETUBED_COOP_TRIAL_REPAIR -eq '3' -and
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] Suppressing direct outfit for repair trial.' -Quiet)) {
                    throw 'Missing direct outfit omission proof.'
                }
                if ($env:RETUBED_COOP_TRIAL_REPAIR -in '2','3') {
                    $missingMag = @(Select-String -LiteralPath $peer.FullName -Pattern '\[Disconnect\] Suppressing direct pack magazine seed=(-?\d+)')
                    if ($missingMag.Count -ne 1) { throw 'Missing backpack magazine omission proof.' }
                    $magSeed = $missingMag[0].Matches[0].Groups[1].Value
                    if (@(Select-String -LiteralPath $log.FullName -SimpleMatch "Restored personal M1911A1_7rd_Magazine seed=$magSeed chamber= rounds=2 ").Count -ne 1) {
                        throw 'Missing unique repaired backpack magazine with matching seed.'
                    }
                }
                if ($env:RETUBED_COOP_TRIAL_REPAIR -in '1','2','3' -and
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] Suppressing direct pistol records for repair trial.' -Quiet)) {
                    throw 'Repair trial did not suppress the direct pistol record.'
                }
                if ($env:RETUBED_COOP_TRIAL_BLOCK_GEAR -eq '1' -and
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] PASS blocked gear twice, cleared each original once and hid wrist prompt.').Count -ne 1) {
                    throw 'Missing blocked gear recovery proof.'
                }
                $sentPistol = @(Select-String -LiteralPath $peer.FullName -Pattern '\[Disconnect\] Sent personal pistol index=\d+ seed=(-?\d+)')
                if ($sentPistol.Count -ne 1) { throw 'Missing personal pistol snapshot.' }
                $identity = $sentPistol[0].Matches[0].Groups[1].Value
                if (@(Select-String -LiteralPath $log.FullName -Pattern "Restored personal M1911A1 seed=$identity chamber=[1-9]\d* rounds=3 mounts=1").Count -ne 1 -or
                    @(Select-String -LiteralPath $peer.FullName -SimpleMatch '[Disconnect] PASS removed guest pistol assembly.').Count -ne 1) {
                    throw 'Expected one loaded pistol drop and one guest assembly removal.'
                }
                foreach ($proof in @('[Disconnect] PASS retained avatar and released physical belt item at 30 seconds.',
                        'Reconnected to standing avatar.',
                        'PASS verified new guest endpoint on reconnect.')) {
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
                }
                if (!(Select-String -LiteralPath $peer.FullName -SimpleMatch 'Returned to last tracked position.' -Quiet)) {
                    throw 'Missing guest position correction.'
                }
            }
            if ($env:RETUBED_COOP_TRIAL_HOST_RETRY -eq '1' -and
                !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Tube] PASS locked host stash recovered from disk.' -Quiet)) {
                throw 'Missing host extraction recovery proof.'
            }
            if ($env:RETUBED_COOP_TRIAL_SAVE_RETRY -eq '1') {
                foreach ($proof in @('[Tube] PASS locked guest stash left extraction uncommitted.',
                        '[Tube] PASS guest stash saved after retry.')) {
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
                }
            }
            $tube = "PASS private extraction $packId"
            if ((Select-String -LiteralPath $log.FullName,$peer.FullName -SimpleMatch '[Tube] Testing' -Quiet) -or
                $env:RETUBED_COOP_TRIAL_SEED -eq '-2000510018') {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "$tube added=0" -Quiet) -or
                    !(Select-String -LiteralPath $peer.FullName -SimpleMatch "$tube added=1" -Quiet)) {
                    throw 'Private extraction did not credit only the guest.'
                }
                foreach ($path in @($log.FullName, $peer.FullName)) {
                    if (!(Select-String -LiteralPath $path -SimpleMatch "PASS shared grid withdrawal $packId" -Quiet)) {
                        throw 'Missing public item after grid withdrawal.'
                    }
                }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS reload host=False items=1' -Quiet)) {
                    throw 'Missing guest stash reload confirmation.'
                }
                $parts = if ($env:RETUBED_COOP_TRIAL_GUN_GRID -eq '1') { 3 } elseif ($env:RETUBED_COOP_TRIAL_GUNS -eq 'handover') { 3 } else { 1 }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch "[Orders] PASS guest tube and extraction objectives parts=$parts" -Quiet)) {
                    throw 'Guest extraction was missing native work order credit.'
                }
                Write-Host "PASS public withdrawal and private pneumatic extraction $packId"
            } else {
                Write-Warning 'No open extraction grid in this layout. Private extraction was skipped.'
            }
            Write-Host "PASS matching public pickup $($actual.Matches[0].Groups[1].Value)"
            Write-Host "PASS matching recycler $($credited.Matches[0].Groups[1].Value)"
            Write-Host "PASS matching loot $($body.Matches[0].Groups[1].Value)"
            Write-Host "PASS matching facility actors $($seen.Matches[0].Groups[1].Value)"
        }
        if ($Pair -and $Combat -and !$Campaign -and $env:RETUBED_COOP_TRIAL_LOOK -eq '1') {
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS remote outfit, gloves, headwear and holstered pistol.' -Quiet) -or
                (!$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS remote holster cleared. Magazine and Magma45 visible on drawn pistol.' -Quiet))) {
                throw 'Remote player appearance or holster trial incomplete.'
            }
            if (!$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS live outfit swap' -Quiet)) {
                throw 'Remote live gear change incomplete.'
            }
            Write-Host 'PASS mirror clothing, gloves and native holster'
        }
        if ($Pair -and !$Combat -and !$Threat -and !$Revive) {
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS received and decoded remote Opus tone' -Quiet)) {
                throw 'Missing Opus voice confirmation.'
            }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS both ping kinds rendered and expired' -Quiet)) {
                throw 'Missing ping render and expiry confirmation.'
            }
            if (!$HostAddress) {
                $peer = Get-ChildItem "$project\build\lab\PairGuest\logs" -Filter 'player_*.log' |
                    Sort-Object LastWriteTime -Descending | Select-Object -First 1
                $sent = Select-String -LiteralPath $log.FullName -Pattern 'Ping locations (.+)' | Select-Object -Last 1
                $seen = Select-String -LiteralPath $peer.FullName -Pattern 'Ping locations (.+)' | Select-Object -Last 1
                if (!$sent -or !$seen -or $peer.LastWriteTime -lt $started -or
                    $sent.Matches[0].Groups[1].Value -ne $seen.Matches[0].Groups[1].Value) {
                    throw 'Ping coordinates diverged.'
                }
                Write-Host 'PASS matching ping coordinates'
            }
        }
        if ($Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest magazine swap, loose empty and third shot' -Quiet)) {
            throw 'Missing guest reload and third shot.'
        }
        if ($Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest pulled slide and chambered from closed bolt' -Quiet)) {
            throw 'Missing manual slide and chamber verification.'
        }
        if ($Pistol -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS native grip alignment' -Quiet)) {
            throw 'Missing guest grip alignment verification.'
        }
        if ($Pistol -and !$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS shared glove fingers and trigger' -Quiet)) {
            throw 'Missing remote glove grip and trigger verification.'
        }
        if ($Pistol -and !$Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS loaded pistol hand transfers' -Quiet)) {
            throw 'Missing loaded pistol transfer verification.'
        }
        if ($Pistol -and !$Magazine -and !$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS two-handed pistol support' -Quiet)) {
            throw 'Missing two-handed pistol support verification.'
        }
        if ($Magazine -and $HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS loose and inserted cartridges, chamber feed and depletion' -Quiet)) {
            throw 'Missing guest cartridge rendering checks.'
        }
        if ($Magazine -and !$HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS slide glove release' -Quiet)) {
            throw 'Missing remote slide grip and release verification.'
        }
        if ($Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS shared Magma45 through pickup and return' -Quiet)) {
            throw 'Missing shared attachment verification.'
        }
        if ($Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest removed and reinstalled threaded Magma45.' -Quiet)) {
            throw 'Missing threaded suppressor verification.'
        }
        if ($Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS shared magazine fed second shot' -Quiet)) {
            throw 'Missing magazine cycle verification.'
        }
        if ($Pistol -and !$Magazine -and !$HostAddress -and
            (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS live host shot after loaded guest handback.' -Quiet) -or
             !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS host health after shared pistol handback.' -Quiet) -or
             !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS missing shooter and dry fire leave shared pistol credit unchanged.' -Quiet))) {
            throw 'Missing shared pistol work order handback.'
        }
        if ($Pistol -and !$Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest fired shared pistol once' -Quiet)) {
            throw 'Missing shared gun verification.'
        }
        if ($Pistol -and !$Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS shared pistol stowed and drawn from native belt' -Quiet)) {
            throw 'Missing shared pistol holster verification.'
        }
        if ($Pistol -and !$Magazine -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest chest rig storage and draw' -Quiet)) {
            throw 'Missing shared chest rig verification.'
        }
        if ($Rifle -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest removed and dropped foregrip' -Quiet)) {
            throw 'Missing guest foregrip removal and release.'
        }
        if ($Rifle -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS guest reinstalled foregrip' -Quiet)) {
            throw 'Missing guest foregrip installation verification.'
        }
        if ($Rifle -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS rifle aim and release' -Quiet)) {
            throw 'Missing rifle foregrip verification.'
        }
        if ($Handoff -and $env:RETUBED_COOP_TRIAL_PIN -in 'No69','Buttons','RightButtons') {
            if ($env:RETUBED_COOP_TRIAL_PIN -in 'Buttons','RightButtons' -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Pins] PASS stationary wrist button turns.' -Quiet)) {
                throw 'Missing button-only turn'
            }
            foreach ($proof in @('[Pins] Partial cap turn retained','[Pins] Reverse turn reduced cap progress','[Pins] Cap removed.',
                    '[Pins] Ribbon released in flight.', '[Pins] PASS shared item handoff, cap, ribbon, impact and retirement')) {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
            }
        }
        if ($Handoff -and $env:RETUBED_COOP_TRIAL_PIN -in '1','M84') {
            foreach ($proof in @('[Pins] Ring pulled, lever held.', '[Pins] Lever detached after release.',
                    '[Pins] PASS shared item handoff, grenade pull, release, explosion and retirement')) {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
            }
            if ($env:RETUBED_COOP_TRIAL_PIN -eq 'M84' -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Pins] First safety removed.' -Quiet)) {
                throw 'M84 safety removal missing'
            }
        }
        if ($Handoff -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS shared item handoff' -Quiet)) {
            throw 'Missing shared item transfer confirmation.'
        }
        if ($Revive) {
            if ($HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS death plane returned guest within reach.' -Quiet)) {
                throw 'Missing guest fall recovery.'
            }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS fallen mirror body and sustained grab.' -Quiet)) {
                throw 'Missing ragdoll grab verification.'
            }
            $proof = if ($HostAddress) { 'PASS guest scripted kill reported.' } else { 'PASS host scripted death intercepted.' }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
        }
        if ($Revive -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS downed movement and pickup blocked, grab restored on revive.' -Quiet)) {
            throw 'Missing downed movement and pickup verification.'
        }
        if ($Revive -and !(Select-String -LiteralPath $log.FullName -SimpleMatch 'saw both revives and wipe' -Quiet)) {
            throw 'Missing revival or wipe evidence.'
        }
        $proof = if ($HostAddress) { 'PASS native guest health' } else { 'PASS live Sosig' }
        if ($SwitchTargets) {
            foreach ($proofText in 'PASS guard switched from downed guest to visible host.', 'PASS guard switched from downed host to revived guest.') {
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proofText -Quiet)) { throw "Missing $proofText" }
            }
        }
        if ($Threat -and !(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) {
            throw "Missing combat confirmation $proof"
        }
        if ($ReturnFire) {
            if (!$HostAddress -and
                (!(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS rejected guest shot left projectiles and credit at zero.' -Quiet) -or
                 !(Select-String -LiteralPath $log.FullName -SimpleMatch 'PASS one guest shooting objective increment per volley.' -Quiet))) {
                throw 'Missing shooting objective confirmation.'
            }
            if (!$HostAddress -and $env:RETUBED_COOP_BUCKSHOT -ne '1' -and $env:RETUBED_COOP_SUPPRESSED -ne '1' -and
                !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Orders] PASS unmounted suppressor expired without a projectile or credit.' -Quiet)) {
                throw 'Missing bare pistol suppressor rejection.'
            }
            if ($env:RETUBED_COOP_SUPPRESSED -eq '1' -and $env:RETUBED_COOP_BUCKSHOT -ne '1') {
                $omission = if ($HostAddress) { '[CoopTrial] PASS omitted device and genuine suppressed shot acknowledged.' }
                    else { '[Orders] PASS omitted suppressor expired without a projectile or credit.' }
                if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $omission -Quiet)) {
                    throw "Missing mounted suppressor check $omission"
                }
            }
            $replyProof = if ($HostAddress) { 'PASS native guest firearm' } else { 'PASS guest projectile damaged host guard' }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $replyProof -Quiet)) {
                throw "Missing return-fire confirmation $replyProof"
            }
        }
        if ($Threat -and $Pair -and $env:RETUBED_COOP_TRIAL_ARMOR -eq '1') {
            if (!$HostAddress) {
                foreach ($proof in @('[Armor] PASS guest torso melee reduced','[Armor] PASS both guest hands and melee ownership.',
                    '[Armor] PASS native overpressure range, cover, source and falloff',
                    '[Armor] Hit Co-op left hand hitbox','[Armor] PASS host shot guest hand damage=')) {
                    if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $proof -Quiet)) { throw "Missing $proof" }
                }
            }
            if ($HostAddress -and !(Select-String -LiteralPath $log.FullName -SimpleMatch '[Armor] PASS remote blast particles and spatial audio queued' -Quiet)) {
                throw 'Missing remote blast presentation'
            }
            $armorProof = if ($HostAddress) { 'PASS removed guest armor.' } else { 'PASS native protection reduced guard damage and cleared after removal.' }
            if (!(Select-String -LiteralPath $log.FullName -SimpleMatch $armorProof -Quiet)) {
                throw "Missing armor verification $armorProof"
            }
        }
        if ($Threat -and $Pair -and !$HostAddress) {
            $guestLog = Get-ChildItem "$project\build\lab\PairGuest\logs" -Filter 'player_*.log' |
                Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($ReturnFire) {
                $vector = 'projectile direction=\(([-\d.]+), ([-\d.]+), ([-\d.]+)\)'
                $sent = @(Select-String -LiteralPath $guestLog.FullName -Pattern "Guest $vector")
                $received = @(Select-String -LiteralPath $log.FullName -Pattern "Host $vector")
                if ($sent.Count -ne 1 -or $received.Count -ne 1) {
                    throw 'Expected one native projectile and one host projectile.'
                }
                foreach ($axis in 1..3) {
                    $a = [double]$sent[0].Matches[0].Groups[$axis].Value
                    $b = [double]$received[0].Matches[0].Groups[$axis].Value
                    if ([Math]::Abs($a - $b) -gt 0.00001) {
                        throw "Guest projectile direction differs on axis $axis ($a vs $b)."
                    }
                }
                $guestSpeed = [double]([regex]::Match($sent[0].Line, 'speed=([\d.]+)').Groups[1].Value)
                $hostSpeed = [double]([regex]::Match($received[0].Line, 'speed=([\d.]+)').Groups[1].Value)
                if ($guestSpeed -le 0 -or [Math]::Abs($guestSpeed - $hostSpeed) -gt 0.001) {
                    throw "Projectile speed differs ($guestSpeed vs $hostSpeed)."
                }
                Write-Host "PASS matching native projectile direction and speed $hostSpeed"
                if ($env:RETUBED_COOP_BUCKSHOT -eq '1') {
                    $pelletPattern = 'Pellet (\d+) direction=\(([-\d.]+), ([-\d.]+), ([-\d.]+)\) speed=([\d.]+)'
                    $native = @(Select-String -LiteralPath $guestLog.FullName -Pattern $pelletPattern)
                    $replica = @(Select-String -LiteralPath $log.FullName -Pattern $pelletPattern)
                    if ($native.Count -ne 9 -or $replica.Count -ne 9) { throw 'Expected nine 00 buck pellets on both peers.' }
                    for ($i = 0; $i -lt 9; $i++) {
                        $a = $native[$i].Matches[0].Groups
                        $b = $replica[$i].Matches[0].Groups
                        if ([int]$a[1].Value -ne $i -or [int]$b[1].Value -ne $i) { throw 'Pellet order differs.' }
                        foreach ($field in 2..5) {
                            $epsilon = if ($field -eq 5) { 0.001 } else { 0.00001 }
                            if ([Math]::Abs([double]$a[$field].Value - [double]$b[$field].Value) -gt $epsilon) {
                                throw "Pellet $i differs at field $field."
                            }
                        }
                    }
                    Write-Host 'PASS matching nine-pellet pattern and speeds'
                }
            }
            $expected = Select-String -LiteralPath $log.FullName -Pattern 'Final host target health=(\S+)' |
                Select-Object -Last 1
            $actual = Select-String -LiteralPath $guestLog.FullName -Pattern 'Final guest target health=(\S+)' |
                Select-Object -Last 1
            if (!$expected -or !$actual -or $guestLog.LastWriteTime -lt $started -or
                $expected.Matches[0].Groups[1].Value -ne $actual.Matches[0].Groups[1].Value) {
                throw 'Host and guest final health did not converge.'
            }
            Write-Host "PASS matching final health $($actual.Matches[0].Groups[1].Value)"
        }
        if (Select-String -LiteralPath $log.FullName -Pattern 'InternalErrorShader.*Co-op .*anchor' -Quiet) {
            throw 'Hub marker failed shader validation.'
        }
        $cleanupErrors = @(
            '^\s+at Footlong\.(Throwable\.(Throw|GetFinalThrowVelocity)|VirtualJoint\.ResetToLockedPose|Content\.VisualEffectDef\.ReleasePrefab)\s*\('
            "^Can't add component to object that is being destroyed\."
        )
        if ($Campaign -and (Select-String -LiteralPath $log.FullName -Pattern $cleanupErrors -Quiet)) {
            throw "Campaign scene cleanup failed. Inspect $($log.FullName)"
        }
        $summary = Get-Item "$($log.FullName).summary.txt" -ErrorAction SilentlyContinue
        if (!$summary -or $summary.LastWriteTime -lt $started -or
            !(Select-String -LiteralPath $summary.FullName -Pattern '^exceptions: 0 ' -Quiet)) {
            if ($env:RETUBED_COOP_TRIAL_DRAW_TETHER -in '1','Left','Both','Swap' -or $env:RETUBED_COOP_TRIAL_STACK_REMAINDER -eq '1' -or $env:RETUBED_COOP_TRIAL_STACK -eq '1' -or $env:RETUBED_COOP_TRIAL_POCKET_STACK -eq '1' -or $env:RETUBED_COOP_TRIAL_HAND_STACK -eq '1') {
                throw "Gear trial requires zero exceptions. Inspect $logs."
            }
            Write-Warning "Inspect the game exception summary in $logs."
        }
        Write-Host 'PASS Hub smoke test'
    }
} finally {
    foreach ($name in $previous.Keys) {
        # Passing $null through a string parameter can leave an empty variable in PowerShell 7.
        if ($null -eq $previous[$name]) { [Environment]::SetEnvironmentVariable($name, [NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    }
}
