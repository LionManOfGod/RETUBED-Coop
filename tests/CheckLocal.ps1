[CmdletBinding()]
param([switch]$Compatibility, [switch]$TwoWorkers)
# Run from an idle desktop lab. This command does not launch a game.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
Push-Location $project
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    # Finish recursive script discovery before fixtures create temporary subtrees.
    & ./tests/LauncherSyntax.ps1
    & ./tests/PlanSelection.ps1
    & ./tests/TaskSelectionEvidence.ps1
    & ./tests/PlanCommands.ps1

    # One ordered registry for both modes. The default runs in declaration order.
    # Only isolated, synthetic *Evidence.ps1 fixtures belong in these queues.
    $evidence = [ordered]@{
        Shortcut = 2
        ColdReturn = 2
        ColdRescue = 2
        RepeatHands = 2
        TradePark = 1
        TradeAccount = 1
        TradeReopen = 1
        TradeRecovery = 1
        BundleRecovery = 1
        Threat = 1
        ThreatTwo = 1
        ThreatTwoAccount = 1
        HiddenNpc = 1
        RescueRoom = 1
        TransitDecision = 1
        StarterMeat = 2
        MenuShop = 1
        BlockedHandoff = 2
        ShopCold = 2
        RangeDuo = 1
        ShopFailure = 1
        ShopRestore = 2
        PrimerSwap = 1
        HandReturn = 2
        ThirdOutfit = 2
        ThirdLauncher = 1
        LostHost = 1
        SmallRange = 2
        InfectedStarter = 2
        ShuffledVendo = 2
        OfficeRooms = 1
        HoardingMeat = 1
    }
    $runChecks = {
        param([string]$CheckRoot, [string]$CheckNames, [string]$Receipt)
        $ErrorActionPreference = 'Stop'
        Set-Location -LiteralPath $CheckRoot
        $batchTime = [Diagnostics.Stopwatch]::StartNew()
        foreach ($checkName in $CheckNames.Split(',')) {
            $checkTime = [Diagnostics.Stopwatch]::StartNew()
            try {
                & "$CheckRoot/tests/${checkName}Evidence.ps1"
                if (!$?) { throw 'Unsuccessful script exit.' }
            } catch {
                throw "$checkName failed at $($_.InvocationInfo.PositionMessage) $($_.Exception.Message)"
            } finally {
                Write-Host "TIME $checkName $($checkTime.ElapsedMilliseconds)ms"
            }
        }
        Write-Host "TIME evidence batch $($batchTime.ElapsedMilliseconds)ms"
        if ($Receipt) { "$Receipt $CheckNames" }
    }
    if (!$TwoWorkers) {
        & $runChecks $project ($evidence.Keys -join ',')
    } else {
        # These fixtures temporarily mutate process environment variables.
        # Start-Job provides independent processes. Do not use thread jobs here.
        if (@($evidence.Values | Where-Object { $_ -notin 1,2 }).Count) { throw 'Unknown evidence worker.' }
        [void][IO.Directory]::CreateDirectory("$project/build")
        $workers = @()
        $failures = @()
        try {
            foreach ($lane in 1,2) {
                $queue = ($evidence.Keys | Where-Object { $evidence[$_] -eq $lane }) -join ','
                $token = [guid]::NewGuid().ToString('N')
                $worker = Start-Job -ScriptBlock $runChecks -ArgumentList $project,$queue,$token -ErrorAction Stop
                $workers += @{ Job=$worker; Receipt="$token $queue" }
            }
        } finally {
            # Even a failed second start must let the first finish cleanup.
            foreach ($entry in $workers) {
                $job = $entry.Job
                try {
                    $null = Wait-Job -Job $job -Force
                    $receipts = 0
                    Receive-Job -Job $job -ErrorAction Stop | ForEach-Object {
                        if ($_ -is [string] -and $_ -ceq $entry.Receipt) { $receipts++ }
                        else { $_ }
                    }
                    if ($job.State -ne 'Completed' -or $receipts -ne 1) {
                        throw "State $($job.State), completion receipts $receipts."
                    }
                } catch {
                    $failures += "Evidence worker $($job.Id) failed. $($_.Exception.Message)"
                } finally {
                    Remove-Job -Job $job -ErrorAction Continue
                }
            }
        }
        if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
    }
    & ./tests/SoloGuardEvidence.ps1
    git diff --check
    if ($LASTEXITCODE) { throw 'Working tree whitespace check failed.' }
    git diff --cached --check
    if ($LASTEXITCODE) { throw 'Staged whitespace check failed.' }
    if ($Compatibility) {
        & ./tests/BuildCompatibility.ps1
    } else {
        & ./scripts/Build.ps1
    }
    & ./tests/CodecInstall.ps1
    & ./tests/ExportCoop.ps1
    & ./tests/RestoreCoop.ps1
    & ./tests/Tailnet.ps1
    dotnet run --project tests -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Protocol or loopback checks failed.' }
    $hash = (Get-FileHash -LiteralPath ./build/RetubedCoop.dll).Hash
    Write-Host "PASS local checks in $([int]$timer.Elapsed.TotalSeconds)s. Plugin SHA256 $hash"
} finally {
    Pop-Location
}
