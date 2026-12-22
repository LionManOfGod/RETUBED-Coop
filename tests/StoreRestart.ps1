[CmdletBinding()]
param([guid]$ResumeFixture,[switch]$Cash,[switch]$Bundle,[switch]$Trade,[switch]$Deposit,[switch]$BeforeCredit,[switch]$Partial,[switch]$Handoff,[switch]$SplitPurchase,[switch]$Scoop,[switch]$MovedOutlet)
if ($Scoop) {
    if ($Partial -or $Handoff) { throw 'Use -Scoop separately from deposit trials.' }
    $Cash = [switch]$true
    $Bundle = [switch]$true
}
if ($Handoff) { $Cash = $true; $Bundle = $true; if ($Partial) { throw 'Run the two bundle tests separately.' } }
if ($Partial) { $Cash = [switch]$true; $Bundle = [switch]$true }
if ($BeforeCredit) { $Deposit = [switch]$true }
if ($MovedOutlet) {
    if ($Bundle -or $Deposit -or $Trade) { throw 'Use -MovedOutlet with a single withdrawal.' }
    $Cash = [switch]$true
}
if ($Deposit -and ($Bundle -or $Trade)) { throw 'Use -Deposit separately.' }
if ($Deposit) { $Cash = [switch]$true }
if ($SplitPurchase -and ($Cash -or $Trade)) { throw 'Use -SplitPurchase for merchandise only.' }
if ($Trade -and $Cash) { throw 'Trade and cash use separate fixtures.' }
if ($Bundle -and !$Cash) { throw 'Use -Bundle with -Cash.' }
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
$fixture = if ($ResumeFixture) { $ResumeFixture } else { [guid]::NewGuid() }
$proof = "$lab/purchase-$fixture"
$vars = @{
    RETUBED_COOP_TRIAL_PURCHASE = 'write'
    RETUBED_COOP_TRIAL_SPLIT_PURCHASE = [int]$SplitPurchase.IsPresent
    RETUBED_COOP_TRIAL_MOVED_ATM = [int]$MovedOutlet.IsPresent
    RETUBED_COOP_TRIAL_SCOOP = [int]$Scoop.IsPresent
    RETUBED_COOP_PURCHASE_LAB = $proof
    RETUBED_COOP_TRIAL_CASH_HANDOFF = [int]$Handoff.IsPresent
    RETUBED_COOP_TRIAL_PARTIAL = [int]$Partial.IsPresent
    RETUBED_COOP_TRIAL_PRE_CREDIT = [int]$BeforeCredit.IsPresent
    RETUBED_COOP_TRIAL_DEPOSIT = [int]$Deposit.IsPresent
    RETUBED_COOP_TRIAL_BUNDLE = [int]$Bundle.IsPresent
    RETUBED_COOP_TRIAL_CASH = [int]$Cash.IsPresent
    RETUBED_COOP_TRIAL_TRADE = [int]$Trade.IsPresent
    RETUBED_COOP_TRIAL_STORE = $(if ($Cash -or $Trade) { '0' } else { '1' })
    RETUBED_COOP_TRIAL_SEED = '-2000510018'
}
$prior = @{}
try {
    foreach ($name in $vars.Keys) {
        $prior[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$vars[$name])
    }
    if (!$ResumeFixture) {
        New-Item -ItemType Directory -Path $proof | Out-Null
        Write-Host "Disposable store fixture $fixture"
        $profile = Join-Path $project "build\lab\PairHost\profiles\$fixture"
        $exe = (Resolve-Path "$project/../../recompdata/game/RETUBED.exe").Path
        $watch = Start-Job -ArgumentList $profile,$exe,$proof -ScriptBlock {
            param($profile,$exe,$proof)
            $ErrorActionPreference = 'Stop'
            $start = Get-Date
            while (!(Test-Path -LiteralPath "$proof/committed")) {
                if ((Get-Date) -gt $start.AddMinutes(3)) { throw 'Store commit timed out.' }
                Start-Sleep -Milliseconds 150
            }
            # Only interrupt the game created for this exact, fresh lab profile.
            $arg = '(?:^|\s)-recomp-userdata\s+"?' + [regex]::Escape($profile) + '"?(?:\s|$)'
            $matchesFound = @(Get-CimInstance Win32_Process -Filter "Name='RETUBED.exe'" | Where-Object {
                $_.ExecutablePath -eq $exe -and $_.CommandLine -match $arg -and $_.CreationDate -ge $start.AddSeconds(-10)
            })
            if ($matchesFound.Count -ne 1) { throw 'Could not identify the disposable checkout host.' }
            $game = Get-Process -Id $matchesFound[0].ProcessId
            if ($game.Path -ne $exe -or [Math]::Abs(($game.StartTime-$matchesFound[0].CreationDate).TotalSeconds) -gt 0.01) {
                throw 'Checkout process changed.'
            }
            Stop-Process -InputObject $game -Force
            if (!$game.WaitForExit(10000)) { throw 'Checkout host still running.' }
            'PASS interrupted disposable host after checkout'
        }
        try {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fixture
        } finally {
            if ($watch.State -eq 'Running') { Wait-Job $watch -Timeout 5 | Out-Null }
            try { Receive-Job $watch -ErrorAction Stop } finally { Remove-Job $watch -Force }
        }
    }
    $fresh = [guid]::NewGuid()
    $dir = New-Item -ItemType Directory -Path "$lab/purchase-$fresh"
    Copy-Item -LiteralPath "$proof/committed" -Destination $dir.FullName
    & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $fixture -NewProfile $fresh
    $slot = "$lab/PairHost/profiles/$fresh/coop/slot-1"
    if ($Trade) {
        $decision = "$slot/trade.pending"
        $staged = @(Get-ChildItem "$slot/guests/*.account.trade")
        $seller = @(Get-ChildItem "$slot/host/*.account")
        if (!(Test-Path -LiteralPath $decision) -or $staged.Count -ne 1 -or $seller.Count -ne 1 -or
            (Get-ChildItem "$slot/host/*.account.trade")) { throw 'Not interrupted between trade replacements.' }
        $expected = (Get-FileHash -LiteralPath $staged[0].FullName).Hash
        $paid = (Get-FileHash -LiteralPath $seller[0].FullName).Hash
        $guestFile = $staged[0].FullName -replace '\.trade$',''
        $env:RETUBED_COOP_PURCHASE_LAB = $dir.FullName
        $env:RETUBED_COOP_TRIAL_PURCHASE = 'read'
        Write-Host "Resuming trade in $fresh"
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
        if ((Test-Path -LiteralPath $decision) -or (Test-Path -LiteralPath $staged[0].FullName) -or
            (Get-FileHash -LiteralPath $guestFile).Hash -ne $expected -or
            (Get-FileHash -LiteralPath $seller[0].FullName).Hash -ne $paid) { throw 'Trade replay changed either account.' }
        Write-Host 'PASS recovered buyer exactly once with unchanged seller payment.'
        return
    }
    function Get-StoreHeader { [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$slot/stores.bin"),0,4) }
    if ($Deposit) {
        function Assert-Deposit {
            if ((Get-StoreHeader) -ne 'STK1') { throw 'Unexpected delivery after deposit.' }
            foreach ($role in @('host','guests')) {
                $files = @(Get-ChildItem "$slot/$role/*.account")
                $amount = if ($role -eq 'host') { 0 } else { 50 }
                if ($files.Count -ne 1 -or [BitConverter]::ToInt32([IO.File]::ReadAllBytes($files[0].FullName),20) -ne $amount) {
                    throw "Unexpected $role wallet after deposit."
                }
            }
        }
        if ($BeforeCredit) {
            $pending = @(Get-ChildItem "$slot/guests/*.account.deposit")
            if ($pending.Count -ne 1) { throw 'Missing pending guest deposit.' }
            $target = $pending[0].FullName -replace '\.deposit$',''
            if (((Test-Path -LiteralPath $target) -and [BitConverter]::ToInt32([IO.File]::ReadAllBytes($target),20) -ne 0) -or
                [BitConverter]::ToInt32([IO.File]::ReadAllBytes("$target.new"),20) -ne 50) {
                throw 'Wallet already replaced or wrong pending balance.'
            }
            $expected = (Get-FileHash -LiteralPath "$target.new").Hash
        } else { Assert-Deposit }
        $env:RETUBED_COOP_PURCHASE_LAB = $dir.FullName
        $env:RETUBED_COOP_TRIAL_PURCHASE = 'read'
        Write-Host "Resuming deposit in $fresh"
        & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
        Assert-Deposit
        if ($BeforeCredit -and ((Test-Path -LiteralPath "$target.deposit") -or
            (Get-FileHash -LiteralPath $target).Hash -ne $expected)) { throw 'Incomplete deposit recovery.' }
        Write-Host 'PASS locked deposit retry survived interruption before coin removal, only the holder credited.'
        return
    }
    if ((Get-StoreHeader) -ne 'STK3') { throw 'Expected outstanding delivery in copied slot.' }
    $record = (Get-Content -LiteralPath "$dir/committed" -Raw).Trim().Split(' ')
    $units = if ($Bundle) { 2 } else { 1 }
    if ($record.Count -ne 2 -or $record[0].Split(',').Count -ne $units) { throw 'Wrong number of paid items.' }
    if ($SplitPurchase) {
        $taken = [guid]::ParseExact((Get-Content -LiteralPath "$proof/taken" -Raw).Trim(),'N')
        if ($taken -eq [guid]::ParseExact($record[0],'N')) { throw 'Collected unit still marked outstanding.' }
    } elseif (Test-Path -LiteralPath "$proof/taken") { throw 'Resume this fixture with -SplitPurchase.' }
    $accounts = @(Get-ChildItem "$slot/guests/*.account")
    if ($Cash) { $accounts += @(Get-ChildItem "$slot/host/*.account") }
    if ($accounts.Count -ne (1 + [int]$Cash.IsPresent)) { throw 'Missing campaign account.' }
    $hashes = @{}
    foreach ($account in $accounts) { $hashes[$account.FullName] = (Get-FileHash -LiteralPath $account.FullName).Hash }
    Write-Host "Recovering in $fresh"
    $env:RETUBED_COOP_PURCHASE_LAB = $dir.FullName
    $env:RETUBED_COOP_TRIAL_PURCHASE = 'read'
    $env:RETUBED_COOP_TRIAL_STORE = '0'
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
    if ((Get-StoreHeader) -ne 'STK1' -or !(Test-Path -LiteralPath "$dir/collected")) {
        throw 'Unexpected receipt after pickup.'
    }
    if ($MovedOutlet) {
        $log = Get-ChildItem "$lab/PairHost/logs/player_*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $marker = "[ATM] Recovered moved outlet amount=50 product=$($record[1])"
        $proofs = @(Select-String -LiteralPath $log.FullName -Pattern '^\[ATM\] Recovered moved outlet ')
        if ($proofs.Count -ne 1 -or $proofs[0].Line -cne $marker -or
            !(Select-String -LiteralPath $log.FullName -SimpleMatch "$fresh" -Quiet)) {
            throw 'Missing unique ATM recovery.'
        }
    }
    foreach ($file in $hashes.Keys) {
        if ($Handoff) {
            if ([BitConverter]::ToInt32([IO.File]::ReadAllBytes($file),20) -ne 50 -or
                [BitConverter]::ToInt32([IO.File]::ReadAllBytes("$file.bak"),20) -ne 0 -or
                (Test-Path -LiteralPath "$file.deposit")) { throw 'Incorrect holder payment after bundle handoff.' }
            continue
        }
        if ($Partial -and (Split-Path (Split-Path $file) -Leaf) -eq 'host') {
            if ([BitConverter]::ToInt32([IO.File]::ReadAllBytes($file),20) -ne 100 -or
                [BitConverter]::ToInt32([IO.File]::ReadAllBytes("$file.bak"),20) -ne 50 -or
                (Test-Path -LiteralPath "$file.deposit")) { throw 'Incorrect partial bundle credit.' }
            continue
        }
        if ((Get-FileHash -LiteralPath $file).Hash -ne $hashes[$file]) { throw "Pickup changed $file" }
    }
    if ($Handoff) { Write-Host 'PASS two slot contacts, host and guest each received 50 once.'; return }
    if ($Partial) { Write-Host 'PASS bundle paid 50 then 100 to holder only through locked retry.'; return }
    if ($SplitPurchase) { Write-Host "PASS guest collected $taken before interruption, host recovered only $($record[0]) with unchanged payment."; return }
    if ($Scoop) {
        if ((Get-Content -LiteralPath "$dir/scooped" -Raw).Trim() -ne $record[1]) { throw 'Missing scoop proof.' }
        Write-Host 'PASS held bundle dropped after locked scoop, collected both receipts on retry with unchanged accounts.'
        return
    }
    Write-Host "PASS host pickup of $units item(s) after restart and save lock with unchanged account files."
} finally {
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
