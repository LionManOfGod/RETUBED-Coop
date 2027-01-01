# Dot-sourced only for the disposable OutfitLoss observer run.
function Assert-ThirdLaunch {
    param([string]$LabRoot,[guid]$Id,[string]$Role)
    if ($Role -cnotin 'Host','Guest','Observer' -or $Id -eq [guid]::Empty) {
        throw 'Invalid observer role or session.'
    }
    $expected = @{
        RETUBED_COOP_TRIAL_SEED = '-2000510018'
        RETUBED_COOP_TRIAL_DISCONNECT = '1'
        RETUBED_COOP_TRIAL_HAND_STACK = '1'
        RETUBED_COOP_TRIAL_REPAIR = '3'
        RETUBED_COOP_TRIAL_OUTFIT_LOSS = '1'
    }
    if ($env:RETUBED_COOP_TRIAL_BURST_PAYMENT -eq '1') { $expected.RETUBED_COOP_TRIAL_BURST_PAYMENT = '1' }
    if ($Role -ne 'Host') {
        $expected.RETUBED_COOP_TRIAL_SWITCH = '0' # Parent Start-Hub sets the switch explicitly.
        $expected.RETUBED_COOP_TRIAL_THIRD = "$Id"
        $expected.RETUBED_COOP_TRIAL_ROLE = $Role
    }
    foreach ($name in $expected.Keys) {
        if ([Environment]::GetEnvironmentVariable($name) -cne $expected[$name]) {
            throw "Third observer requires the OutfitLoss fixture ($name)."
        }
    }
    foreach ($entry in Get-ChildItem Env:RETUBED_COOP_TRIAL_*) {
        if ($entry.Value -and !$expected.ContainsKey($entry.Name)) {
            throw "Conflicting observer fixture $($entry.Name)."
        }
    }
    $proof = Join-Path $LabRoot "third-$Id"
    $roles = if ($Role -ceq 'Host') { 'Host','Guest','Observer' } else { $Role }
    $paths = @((Split-Path -Parent $LabRoot), $LabRoot, $proof)
    foreach ($name in $roles) {
        $base = Join-Path $LabRoot "Pair$name"
        $paths += $base,"$base\profiles","$base\logs","$base\BepInEx","$base\BepInEx\plugins","$base\BepInEx\core"
        if (Test-Path -LiteralPath "$base\profiles\$Id") { throw "Expected a fresh $name profile." }
    }
    foreach ($path in $paths) {
        if (!(Test-Path -LiteralPath $path)) { continue }
        $folder = Get-Item -Force -LiteralPath $path
        if (!$folder.PSIsContainer -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Expected an ordinary observer lab directory at $path."
        }
    }
    if ($Role -ceq 'Host') {
        [IO.Directory]::CreateDirectory($LabRoot) | Out-Null
        New-Item -ItemType Directory -Path $proof -ErrorAction Stop | Out-Null
    } elseif (!(Test-Path -LiteralPath $proof -PathType Container)) {
        throw 'Third observer rendezvous missing.'
    }
}

function Invoke-ThirdLaunch {
    param([string]$Launcher,[guid]$Id,[string]$Install,[string]$Interpreter,[string]$GameLaunch,[string[]]$GameArgs)
    $jobs = @()
    $problems = @()
    try {
        foreach ($name in 'Guest','Observer') {
            $jobs += Start-Job -ScriptBlock {
                param($launcher,$id,$install,$name)
                $ErrorActionPreference = 'Stop'
                Start-Sleep -Seconds $(if ($name -eq 'Guest') { 12 } else { 24 })
                $env:RETUBED_COOP_TRIAL_ROLE = $name
                & $launcher -Pair -Campaign -ThirdObserver -Session $id -Root $install -HostAddress '127.0.0.1'
            } -ArgumentList $Launcher,"$Id",$Install,$name
        }
        & $Interpreter $GameLaunch @GameArgs
        if ($LASTEXITCODE -ne 0) { throw "Third observer host exited with code $LASTEXITCODE." }
    } finally {
        # Always drain both guest jobs, even if either role fails.
        foreach ($job in $jobs) {
            try {
                Wait-Job -Job $job | Out-Null
                Receive-Job -Job $job -ErrorAction Stop
                if ($job.State -ne 'Completed') { throw "Observer lab job ended in state $($job.State)." }
            } catch {
                $problems += $_.Exception.Message
            } finally {
                Remove-Job -Job $job -ErrorAction SilentlyContinue
            }
        }
        if ($problems.Count) { throw ($problems -join [Environment]::NewLine) }
    }
}

function Assert-ThirdLogs {
    param([string]$LabRoot,[guid]$Id,[datetime]$Since)
    $players = @{}
    $ports = @()
    $layout = $null
    foreach ($name in 'Host','Guest','Observer') {
        $base = Join-Path $LabRoot "Pair$name"
        $logs = @(Get-ChildItem -LiteralPath "$base\logs" -Filter 'player_*.log' -File |
            Where-Object { $_.CreationTime -ge $Since })
        if ($logs.Count -ne 1) { throw "Expected one fresh $name observer log." }
        $file = $logs[0]
        $summary = @(Get-Content -LiteralPath "$($file.FullName).summary.txt" -TotalCount 3)
        $lines = @(Get-Content -LiteralPath $file.FullName)
        $folders = @($lines -cmatch '^\[Recomp\] user data folder ')
        if ($summary.Count -ne 3 -or (Split-Path -Leaf $summary[0]) -cne $file.Name -or
            $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
            $folders.Count -ne 1 -or $folders[0] -ne "[Recomp] user data folder (-recomp-userdata): $base\profiles\$Id" -or
            $lines -match '^\[(Error|Fatal)\s*:Multiplayer by LionManOfGod\]|^\[Disconnect\] Declined gear drop') {
            throw "Wrong profile or unclean $name observer log."
        }
        $bound = @($lines -cmatch '^\[Third\] Bound')
        if ($bound.Count -ne 1 -or
            $bound[0] -cnotmatch "^\[Third\] Bound role=$name player=([1-9]\d*) port=([1-9]\d*) session=$Id$") {
            throw "Missing unique $name binding."
        }
        $player = [uint64]$Matches[1]
        $port = [uint16]$Matches[2]
        if ($players.Values -contains $player -or $ports -contains $port -or
            (($name -ceq 'Host') -ne ($port -eq 28761))) {
            throw "Duplicate player or unexpected $name loopback endpoint."
        }
        $players[$name] = $player
        $ports += $port
        $generated = @($lines -cmatch '^\[Campaign\] Generated ')
        if ($generated.Count -ne 1 -or
            $generated[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=\S+ rooms=[1-9]\d* layout=[0-9A-F]{8}$' -or
            ($layout -and $layout -cne $generated[0]) -or
            [array]::IndexOf($lines,$bound[0]) -ge [array]::IndexOf($lines,$generated[0])) {
            throw "Missing matching $name observer layout after binding."
        }
        $layout = $generated[0]
        $rosters = @($lines -cmatch '^\[Third\] Roster')
        if ($name -ceq 'Host') {
            if ($rosters.Count -ne 1 -or [array]::IndexOf($lines,$rosters[0]) -le [array]::IndexOf($lines,$bound[0]) -or
                [array]::IndexOf($lines,$rosters[0]) -ge [array]::IndexOf($lines,$layout)) {
                throw 'Missing host roster before generation.'
            }
            $roster = $rosters[0]
        } elseif ($rosters.Count) { throw 'Only host may report roster.' }
        $pass = @($lines -cmatch '^\[Third\] PASS observer')
        if ($name -ceq 'Observer') {
            if ($pass.Count -ne 1 -or $pass[0] -cne '[Third] PASS observer tracking' -or
                [array]::IndexOf($lines,$pass[0]) -le [array]::IndexOf($lines,$layout) -or
                $lines -cmatch '^\[OutfitLoss\]') { throw 'Missing independent observer tracking.' }
        } elseif ($pass.Count) { throw 'Unexpected observer role.' }
        Write-Host "Third $name $($file.Name) loopback port $port"
    }
    if ($roster -cne "[Third] Roster host=$($players.Host) guest=$($players.Guest) observer=$($players.Observer)") {
        throw 'Host roster differs from the three bound players.'
    }
}
