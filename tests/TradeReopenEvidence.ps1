# Import only the two proof readers. No live profiles, backup jobs or game processes.
$ErrorActionPreference = 'Stop'
$errors = $null
$tree = [System.Management.Automation.Language.Parser]::ParseFile(
    "$PSScriptRoot/ReopenTrade.ps1", [ref]$null, [ref]$errors)
if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
foreach ($name in 'Read-ExpectedAudit','Assert-AuditLog') {
    $definitions = @($tree.FindAll({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name
    }, $false))
    if ($definitions.Count -ne 1) { throw "Expected one definition of $name." }
    . ([scriptblock]::Create($definitions[0].Extent.Text))
}

function Write-AuditAccount([string]$Path,[guid]$Owner,[guid]$Ledger,[int]$Cash,[int]$Count,[int]$XP,
                            [int]$Marker=0x3152574F) {
    $w = [IO.BinaryWriter]::new([IO.File]::Create($Path))
    try {
        $w.Write(0x32434352)
        $w.Write($Owner.ToByteArray())
        $w.Write($Cash)
        $w.Write($Count)
        for ($i=0; $i -lt $Count; $i++) {
            # Different UTF-8 byte lengths catch character offsets and fixed record sizes.
            $bytes = [Text.Encoding]::UTF8.GetBytes('{"label":"' + ('π' * ($i+1)) + '"}')
            $w.Write($bytes.Length)
            $w.Write($bytes)
        }
        $w.Write($Marker)
        $w.Write($Ledger.ToByteArray())
        foreach ($resource in 0,0,0) { $w.Write($resource) }
        $w.Write($XP)
        $w.Write([int]($XP / 25))
        for ($i=0; $i -lt $XP / 25; $i++) {
            $bytes = [Text.Encoding]::UTF8.GetBytes("receipt-$i")
            $w.Write($bytes.Length)
            $w.Write($bytes)
        }
    } finally { $w.Dispose() }
}

function Test-AuditCase([string[]]$Lines,[string]$Reject,[string[]]$Report=$clean) {
    [IO.File]::WriteAllLines($log,$Lines)
    [IO.File]::WriteAllLines("$log.summary.txt",$Report)
    try { Assert-AuditLog $role $session $since $expected }
    catch {
        if (!$Reject -or $_.Exception.Message -cne $Reject) { throw }
        return
    }
    if ($Reject) { throw "Unexpected acceptance for $role. Expected $Reject" }
}

$build = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$fixture = 'trade-reopen-' + [guid]::NewGuid().ToString('N')
$lab = (New-Item -ItemType Directory -Path (Join-Path $build.FullName $fixture)).FullName
try {
    $session = [guid]::NewGuid()
    $since = [datetime]::UtcNow.AddMinutes(-1)
    foreach ($role in 'Host','Guest') {
        $pair = Join-Path $lab "Pair$role"
        $folder = [IO.Directory]::CreateDirectory("$pair/accounts").FullName
        $owner = [guid]::NewGuid()
        $ledger = [guid]::NewGuid()
        $account = Join-Path $folder "$($owner.ToString('N')).account"
        $cash = if ($role -eq 'Guest') { 20 } else { 10 }
        $count = if ($role -eq 'Guest') { 2 } else { 0 }
        $xp = if ($role -eq 'Guest') { 25 } else { 50 }
        Write-AuditAccount $account $owner $ledger $cash $count $xp -Marker 0
        try { Read-ExpectedAudit $folder; throw 'Accepted invalid reward ledger.' }
        catch { if ($_.Exception.Message -cne 'Missing trade reward ledger.') { throw } }
        Write-AuditAccount $account $owner $ledger $cash $count $xp
        $expected = Read-ExpectedAudit $folder
        $id = $ledger.ToString('N')
        if ($expected -cne "[Orders] Reopened ledger=$id cash=$cash stash=$count xp=$xp") {
            throw "Incorrect $role account evidence."
        }
        $logs = [IO.Directory]::CreateDirectory("$pair/logs").FullName
        $log = Join-Path $logs 'player_fixture.log'
        $clean = @($log,'exceptions: 0 (0 distinct)','no crash')
        $path = "[Recomp] user data folder (-recomp-userdata): $(Join-Path $pair "profiles\$session")"
        $proof = "[Info   :RETUBED Co-op] $expected"
        $pass = '[Info   :RETUBED Co-op] [Orders] PASS payout restart audit'
        $end = '[PortTest] gap coverage final: 0 sites, 0 hits'
        $ok = @($path,$proof,$pass,$end)
        $wrongProfile = "Wrong $role reopen profile."
        $unclean = "Unexpected gameplay or unclean $role shutdown."
        $wrongAudit = "Wrong $role ledger, balance, stash, XP or audit sequence."
        Test-AuditCase $ok
        Test-AuditCase @($path.Replace("$session","$owner"),$proof,$pass,$end) $wrongProfile
        Test-AuditCase ($ok + $path) $wrongProfile
        Test-AuditCase $ok $unclean @($log,'exceptions: 1 (1 distinct)','no crash')
        Test-AuditCase $ok $unclean @($log,$clean[1],'crash')
        Test-AuditCase ($ok + 'System.InvalidOperationException: fixture') $unclean
        Test-AuditCase ($ok + '[Error  :RETUBED Co-op] fixture') $unclean
        Test-AuditCase ($ok + '[Campaign] Generated seed=1') $unclean
        Test-AuditCase $ok[0..2] $unclean
        foreach ($other in @(
            $proof.Replace($id,$owner.ToString('N'))
            $proof.Replace("cash=$cash","cash=$($cash + 10)")
            $proof.Replace("stash=$count","stash=$($count + 1)")
            $proof.Replace("xp=$xp","xp=$($xp + 25)")
        )) {
            Test-AuditCase @($path,$other,$pass,$end) $wrongAudit
        }
        Test-AuditCase @($path,$proof,$proof,$pass,$end) $wrongAudit
        Test-AuditCase @($path,$proof,$pass,$pass,$end) $wrongAudit
        Test-AuditCase @($path,$pass,$proof,$end) $wrongAudit
        Test-AuditCase @($path,$proof,$end) $wrongAudit
        Test-AuditCase $ok
        [IO.File]::Copy($log,(Join-Path $logs 'player_extra.log'))
        Test-AuditCase $ok "Expected one new $role process."
    }
    Write-Host 'PASS synthetic seller and buyer ledger, profile, shutdown and ordered reopen evidence.'
} finally {
    $target = Get-Item -LiteralPath $lab
    if ($target.Parent.FullName -ne $build.FullName -or $target.Name -ne $fixture -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic audit path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
