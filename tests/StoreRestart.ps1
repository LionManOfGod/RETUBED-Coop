[CmdletBinding()]
param([guid]$ResumeFixture,[switch]$Cash,[switch]$Bundle,[switch]$Trade,[switch]$Deposit,[switch]$BeforeCredit,[switch]$Partial,[switch]$Handoff,[switch]$BlockedHandoff,[switch]$SplitPurchase,[switch]$DuringCheckout,[switch]$Scoop,[switch]$MovedOutlet,[hashtable]$BundleResult)
$checkBundle = $Scoop -or $Partial -or $Handoff
if ($BlockedHandoff) {
    if (!$Handoff -or !$ResumeFixture -or $ResumeFixture -eq [guid]::Empty -or
        !$PSBoundParameters.ContainsKey('BundleResult') -or $Scoop -or $Partial -or $Deposit -or $BeforeCredit -or
        $MovedOutlet -or $Trade -or $SplitPurchase) { throw 'Blocked ATM requires an isolated bundle reader.' }
    . "$PSScriptRoot/BlockedLog.ps1"
}
if ($PSBoundParameters.ContainsKey('BundleResult') -and (!$checkBundle -or $null -eq $BundleResult -or $BundleResult.Count)) {
    throw 'Provide an empty -BundleResult only with -Scoop, -Partial or -Handoff.'
}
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
if ($DuringCheckout -and ($Cash -or $Trade -or $SplitPurchase)) { throw 'Interrupt a single merchandise sale only.' }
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
    RETUBED_COOP_TRIAL_BLOCKED_HANDOFF = ''
    RETUBED_COOP_TRIAL_CHECKOUT_WRITE = [int]$DuringCheckout.IsPresent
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
            if ([IO.File]::ReadAllText("$proof/committed").StartsWith('refund ')) {
                'PASS interrupted disposable host during checkout before stock replacement'
            } else { 'PASS interrupted disposable host after checkout' }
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
    if ($DuringCheckout) {
        $message = [IO.File]::ReadAllText("$proof/committed")
        if ($message -cnotmatch '^refund ([1-9]\d*) ([1-9]\d*) ([1-9]\d*) (\S+) ([a-f0-9]{32})$') {
            throw 'Missing staged checkout evidence.'
        }
        $product = [uint32]$Matches[1]
        $price = [int]$Matches[2]
        $count = [int]$Matches[3]
        $shop = $Matches[4]
        $delivery = [guid]::ParseExact($Matches[5],'N')
        $buyer = @(Get-ChildItem "$slot/guests/*.account")
        if ($buyer.Count -ne 1) { throw 'Expected a single guest account.' }
        $name = $buyer[0].Name
        $owner = [guid]::ParseExact($buyer[0].BaseName,'N')
        $account = [IO.File]::ReadAllBytes("$slot/guests/$name")
        $intent = [IO.File]::ReadAllBytes("$slot/stores.bin")
        $offset = $intent.Length - 25
        $saved = [IO.File]::ReadAllBytes("$slot/stores.bin.bak")
        if ($offset -ne $saved.Length -or [BitConverter]::ToUInt32($intent,0) -ne 0x324B5453 -or
            [guid]::new([byte[]]$intent[$offset..($offset+15)]) -ne $owner -or $intent[$offset+16] -ne 0 -or
            [BitConverter]::ToInt32($intent,$offset+17) -ne $price -or [BitConverter]::ToInt32($intent,$offset+21) -ne 0 -or
            [BitConverter]::ToInt32($account,20) -ne 0) { throw 'Missing matching debit and pending guest payment.' }
        if ([BitConverter]::ToUInt32($saved,0) -ne 0x314B5453 -or [BitConverter]::ToInt32($saved,4) -ne 1) {
            throw 'Expected one original saved shop.'
        }
        $intent[3] = [byte][char]'1'
        if (![Linq.Enumerable]::SequenceEqual([byte[]]$intent[0..($offset-1)],$saved)) { throw 'Original stock changed during debit.' }
        $expectedStock = (Get-FileHash "$slot/stores.bin.bak").Hash
        $expectedAccount = (Get-FileHash "$slot/guests/$name.bak").Hash
        $debit = (Get-FileHash "$slot/guests/$name").Hash
        [BitConverter]::GetBytes($price).CopyTo($account,20)
        if (![Linq.Enumerable]::SequenceEqual($account,[IO.File]::ReadAllBytes("$slot/guests/$name.bak"))) {
            throw 'Checkout changed more than the wallet.'
        }
        $sale = [IO.BinaryReader]::new([IO.File]::OpenRead("$slot/stores.bin.new"))
        try {
            if ($sale.ReadUInt32() -ne 0x334B5453 -or $sale.ReadInt32() -ne 1 -or $sale.ReadString() -cne $shop -or
                $sale.ReadByte() -eq 0 -or $sale.ReadInt32() -ne ($count-1)) { throw 'Missing staged shelf change.' }
            for ($i=1; $i -lt $count; ++$i) { $null = $sale.ReadBytes(40); $null = $sale.ReadString() }
            if ($sale.ReadInt32() -ne 1 -or [guid]::new($sale.ReadBytes(16)) -ne $delivery -or
                $sale.ReadString() -cne $shop -or $sale.ReadUInt32() -ne $product -or
                $sale.BaseStream.Length-$sale.BaseStream.Position -ne 28) { throw 'Missing staged delivery.' }
        } finally { $sale.Dispose() }
        Write-Host "PASS interrupted before replacement with $count original boxes, intent $price to 0, one staged unit $product."
        $env:RETUBED_COOP_TRIAL_PURCHASE = 'read'
        $env:RETUBED_COOP_TRIAL_STORE = '0'
        $env:RETUBED_COOP_TRIAL_CHECKOUT_WRITE = '0'
        foreach ($pass in 1,2) {
            if ($pass -eq 2) {
                $next = [guid]::NewGuid()
                & "$PSScriptRoot/RestorePair.ps1" -SourceProfile $fresh -NewProfile $next
                $fresh = $next
                $slot = "$lab/PairHost/profiles/$fresh/coop/slot-1"
                $dir = New-Item -ItemType Directory -Path "$lab/purchase-$fresh"
                Copy-Item -LiteralPath "$proof/committed" -Destination $dir.FullName
            }
            $env:RETUBED_COOP_PURCHASE_LAB = $dir.FullName
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
            if ((Get-FileHash "$slot/guests/$name").Hash -ne $expectedAccount -or
                (Get-FileHash "$slot/guests/$name.bak").Hash -ne $debit -or
                (Get-FileHash "$slot/stores.bin").Hash -ne $expectedStock -or
                (Test-Path -LiteralPath "$slot/stores.bin.new") -or
                [IO.File]::ReadAllText("$dir/observed") -cne "$product" -or
                [IO.File]::ReadAllText("$dir/collected") -cne "$product" -or
                [IO.File]::ReadAllText("$dir/finished") -cne 'seen') { throw "Refund or stock mismatch on open $pass." }
            Write-Host "PASS checkout open $pass restored the funded account and original shelves without a delivery."
        }
        return
    }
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
    if ($checkBundle) {
        # A bundle fixture starts with two outstanding 50-unit receipts at the same ATM.
        $commit = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$dir/committed"))
        if ($commit -cnotmatch '\A([0-9a-f]{32}),([0-9a-f]{32}) ([1-9]\d{0,9})\z' -or
            $commit -cne [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$proof/committed"))) {
            throw 'Missing or changed bundle receipt evidence.'
        }
        $ids = @([guid]::ParseExact($Matches[1],'N'),[guid]::ParseExact($Matches[2],'N'))
        $product = [uint32]$Matches[3]
        if ($ids[0] -eq $ids[1] -or [guid]::Empty -in $ids) { throw 'Invalid bundle receipt identities.' }
        $stock = [IO.BinaryReader]::new([IO.File]::OpenRead("$slot/stores.bin"))
        try {
            if ($stock.ReadUInt32() -ne 0x334B5453 -or $stock.ReadInt32() -ne 0 -or $stock.ReadInt32() -ne 2) {
                throw 'Expected an isolated two-coin ATM fixture.'
            }
            $outlet = $null
            $remaining = [Collections.Generic.HashSet[guid]]::new([guid[]]$ids)
            while ($remaining.Count) {
                $savedId = [guid]::new($stock.ReadBytes(16))
                $key = $stock.ReadString()
                if (!$remaining.Remove($savedId) -or $key -cnotmatch '\Aatm/[A-F0-9]{8}/50\z' -or
                    ($outlet -and $key -cne $outlet) -or $stock.ReadUInt32() -ne $product -or
                    $stock.ReadBytes(28).Length -ne 28) { throw 'Incorrect ATM receipt, outlet or product.' }
                $outlet = $key
            }
            if ($stock.BaseStream.Position -ne $stock.BaseStream.Length) { throw 'Trailing ATM receipt data.' }
        } finally { $stock.Dispose() }
        $owners = @()
        foreach ($role in 'Host','Guest') {
            $owner = [guid]::new([IO.File]::ReadAllBytes("$lab/Pair$role/profiles/$fresh/coop/player.id"))
            $folder = if ($role -eq 'Host') { 'host' } else { 'guests' }
            $files = @(Get-ChildItem -LiteralPath "$slot/$folder" -File -Filter '*.account')
            if ($owner -eq [guid]::Empty -or $owner -in $owners -or $files.Count -ne 1 -or
                $files[0].BaseName -cne $owner.ToString('N')) { throw "Wrong $role ATM account." }
            $owners += $owner
            $data = [IO.File]::ReadAllBytes($files[0].FullName)
            if ($data.Length -lt 28 -or [guid]::new([byte[]]$data[4..19]) -ne $owner -or
                [BitConverter]::ToInt32($data,20) -ne 0) { throw "Wrong initial $role ATM wallet." }
        }
        if (@(Get-ChildItem -LiteralPath $dir.FullName -Force).Count -ne 1) { throw 'Stale ATM pickup evidence.' }
        $pickupStart = [datetime]::UtcNow
    }
    if ($MovedOutlet) { $pickupStart = [datetime]::UtcNow }
    Write-Host "Recovering in $fresh"
    $env:RETUBED_COOP_PURCHASE_LAB = $dir.FullName
    $env:RETUBED_COOP_TRIAL_PURCHASE = 'read'
    $env:RETUBED_COOP_TRIAL_STORE = '0'
    if ($BlockedHandoff) {
        $priorLogs = @{}
        foreach ($side in 'Host','Guest') {
            foreach ($logFile in Get-ChildItem -LiteralPath "$lab/Pair$side/logs" -File -Filter 'player_*.log') {
                $priorLogs[$logFile.FullName] = $true
            }
        }
        $env:RETUBED_COOP_TRIAL_BLOCKED_HANDOFF = $fresh.ToString('D')
    }
    & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $fresh
    $outcome = if ($BlockedHandoff) { 'blocked' } else { 'collected' }
    if ((Get-StoreHeader) -ne 'STK1' -or !(Test-Path -LiteralPath "$dir/$outcome" -PathType Leaf)) {
        throw 'Unexpected receipt after pickup.'
    }
    if ($MovedOutlet) {
        $profile = [IO.Path]::GetFullPath("$lab/PairHost/profiles/$fresh")
        $logs = @(Get-ChildItem "$lab/PairHost/logs/player_*.log" -File | Where-Object {
            $_.LastWriteTimeUtc -ge $pickupStart -and
                (Get-Content -LiteralPath $_.FullName) -ccontains "[Recomp] user data folder (-recomp-userdata): $profile"
        })
        if ($logs.Count -ne 1) { throw 'Expected one fresh moved-outlet host.' }
        $product = [uint32]$record[1]
        $actual = @(Get-Content -LiteralPath $logs[0].FullName | Where-Object {
            $_ -match '^\[ATM\] (Moved scan=|Recovered moved outlet |Restored uncollected cash )|^\[Store\] PASS (host pickup blocked|restored public product=)'
        })
        $expected = @(
            "[ATM] Moved scan=neighbor receipts=1 placed=0 product=$product"
            "[ATM] Moved scan=missing receipts=1 placed=0 product=$product"
            "[ATM] Recovered moved outlet amount=50 product=$product"
            "[ATM] Restored uncollected cash amount=50 product=$product"
            "[ATM] Moved scan=available receipts=1 placed=1 product=$product"
            '[Store] PASS host pickup blocked while save locked.'
            "[Store] PASS restored public product=$product collected once."
        )
        if (($actual -join "`n") -cne ($expected -join "`n")) {
            throw 'Missing, repeated or out-of-order ATM recovery.'
        }
    }
    if ($BlockedHandoff) {
        $blocked = Get-Item -LiteralPath "$dir/blocked" -Force
        if (($blocked.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $blocked.Length -gt 21 -or
            [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($blocked.FullName)) -cnotmatch "\A([1-9]\d{0,9}) $product\z") {
            throw 'Invalid blocked handoff identity.'
        }
        $heldCoin = [uint32]$Matches[1]
        Assert-BlockedPair $fresh $priorLogs $pickupStart $heldCoin $product
    }
    foreach ($file in $hashes.Keys) {
        if ($BlockedHandoff -and (Split-Path (Split-Path $file) -Leaf) -eq 'guests') {
            if ((Get-FileHash -LiteralPath $file).Hash -cne $hashes[$file]) {
                throw 'Blocked contact changed the guest account.'
            }
            continue
        }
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
    if ($checkBundle) {
        $expected = [ordered]@{ observed="$product" }
        if ($Scoop) { $expected.scooped = "$product" }
        if ($BlockedHandoff) { $expected.blocked = "$heldCoin $product" }
        else { $expected.collected = "$product" }
        $expected.finished = 'seen'
        $until = [datetime]::UtcNow
        foreach ($step in $expected.Keys) {
            $marker = Get-Item -LiteralPath "$dir/$step"
            if ($marker.LastWriteTimeUtc -lt $pickupStart -or $marker.LastWriteTimeUtc -gt $until -or
                [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($marker.FullName)) -cne $expected[$step]) {
                throw "Stale or incorrect ATM pickup evidence for $step."
            }
            $pickupStart = $marker.LastWriteTimeUtc
        }
        if (@(Get-ChildItem -LiteralPath $dir.FullName -Force).Count -ne ($expected.Count + 1) -or
            [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$dir/committed")) -cne $commit -or
            [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$proof/committed")) -cne $commit) {
            throw 'Unexpected or changed bundle evidence.'
        }
        foreach ($file in $hashes.Keys) {
            if (Test-Path -LiteralPath "$file.deposit") { throw 'Unsettled bundle deposit.' }
        }
        if ($null -ne $BundleResult) {
            $BundleResult.Fixture = $fixture
            $BundleResult.Recovered = $fresh
        }
    }
    if ($BlockedHandoff) { Write-Host 'PASS host credited once and guest retained the blocked coin.'; return }
    if ($Handoff) { Write-Host 'PASS two slot contacts, host and guest each received 50 once.'; return }
    if ($Partial) { Write-Host 'PASS bundle paid 50 then 100 to holder only through locked retry.'; return }
    if ($SplitPurchase) { Write-Host "PASS guest collected $taken before interruption, host recovered only $($record[0]) with unchanged payment."; return }
    if ($Scoop) {
        Write-Host 'PASS held bundle dropped after locked scoop, collected both receipts on retry with unchanged accounts.'
        return
    }
    Write-Host "PASS host pickup of $units item(s) after restart and save lock with unchanged account files."
} finally {
    foreach ($name in $prior.Keys) {
        if ($null -eq $prior[$name]) { [Environment]::SetEnvironmentVariable($name,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
    }
}
