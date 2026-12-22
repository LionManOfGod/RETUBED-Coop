# Import only proof readers from the real scripts. Never run a campaign or restore.
$ErrorActionPreference = 'Stop'
$readers = @{ 'Read-Accounts'='RepeatCampaign'; 'Get-ShortcutProof'='VerifyCampaign' }
foreach ($name in $readers.Keys) {
    $errors = $null
    $tree = [Management.Automation.Language.Parser]::ParseFile(
        "$PSScriptRoot/$($readers[$name]).ps1",[ref]$null,[ref]$errors)
    if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
    $definitions = @($tree.FindAll({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name
    },$false))
    if ($definitions.Count -ne 1) { throw "Expected one definition of $name." }
    . ([scriptblock]::Create($definitions[0].Extent.Text))
}

function Write-Account([string]$Role,[int]$Cash,[int]$Seed,[string]$Item='MetalContainer_Small',[int]$Count=1) {
    $dir = [IO.Directory]::CreateDirectory("$slot/$Role")
    $owner = $owners[$Role]
    $writer = [IO.BinaryWriter]::new([IO.File]::Create("$($dir.FullName)/$owner.account"))
    try {
        $writer.Write(0x32434352)
        $writer.Write($owner.ToByteArray())
        $writer.Write($Cash)
        $writer.Write($Count)
        $itemJson = @{ Objects=@(@{ ItemDef="extref://footlong.base/$Item"; InstanceSeed=$Seed }) } | ConvertTo-Json -Compress
        $bytes = [Text.Encoding]::UTF8.GetBytes($itemJson)
        for ($i=0; $i -lt $Count; $i++) {
            $writer.Write($bytes.Length)
            $writer.Write($bytes)
        }
        $writer.Write(0x3152574F)
        $writer.Write($ledger.ToByteArray())
        foreach ($field in 1..5) { $writer.Write(0) }
    } finally { $writer.Dispose() }
}

function Assert-Accounts([string]$Reject) {
    $seeds = @{}
    try { $accounts = @(Read-Accounts $seeds -Initial) }
    catch {
        if (!$Reject -or $_.Exception.Message -cne $Reject) { throw }
        return
    }
    if ($Reject) { throw "Accepted invalid victory. Expected $Reject" }
    if ($accounts.Count -ne 2 -or $seeds.host[0] -ne -19 -or $seeds.guests[0] -ne 37) {
        throw 'Failed to read both original items.'
    }
}

function Assert-Shortcut([string]$Role,[string[]]$Lines,[switch]$Legacy,[switch]$Reject) {
    $route = @($Lines -cmatch '^\[Route\] step=')
    try { $actual = Get-ShortcutProof $Role $Lines $route $Legacy.IsPresent }
    catch {
        if (!$Reject -or $_.Exception.Message -cnotmatch '^(Missing (guest shortcut|or out-of-order)|Invalid (Host|Guest) shortcut cards)') { throw }
        return
    }
    if ($Reject -or $actual -cne $attempt) { throw "Unexpected $Role shortcut decision." }
}

$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$folder = 'shortcut-evidence-' + [guid]::NewGuid().ToString('N')
$slot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $folder)).FullName
try {
    $owners = @{ host=[guid]::NewGuid(); guests=[guid]::NewGuid() }
    $ledger = [guid]::NewGuid()
    Write-Account host 40 -19
    Write-Account guests 0 37
    foreach ($reward in $false,$true) {
        $complete = !$reward
        Assert-Accounts
        Write-Account host 39 -19
        Assert-Accounts 'Expected 40 cash in the completed host account.'
        Write-Account host 40 -19
        Write-Account guests 1 37
        Assert-Accounts 'Expected 0 cash in the completed guests account.'
        Write-Account guests 0 37
    }
    Write-Account host 40 0
    Assert-Accounts 'Missing host instance seed at 0.'
    Write-Account host 40 -19
    Write-Account guests 0 37 -Count 2
    Assert-Accounts 'Expected 1 guests extractions.'
    Write-Account guests 0 37 -Item 'M1911A1'
    Assert-Accounts 'Unexpected guests item at 0.'

    $first = 0
    $facilityShuffle = $false
    $warehouse = 'extref://footlong.base/FLevel_Bunker3_Warehouses'
    $opening = '[Route] step=0 count=6 biome=0 floor=0 last=False level=InfectedReach'
    $later = @("[Route] step=1 count=6 biome=0 floor=2 last=False level=$warehouse")
    foreach ($i in 2..4) { $later += "[Route] step=$i count=6 biome=0 floor=$($i+1) last=$($i -eq 4) level=Map$i" }
    $attempt = '[CardTrial] Trying SecCard_L0 then SecCard_L2 on SecLock_L2 (Footlong.Content.SecLockDef)'
    $rejectCard = '[CardTrial] Rejected L0 and retained grip'
    $downGuest = '[CardTrial] PASS downed guest blocked with valid held card'
    $acceptCard = '[CardTrial] PASS guest keycard rejected then accepted once'
    $locked = '[Campaign] PASS locked exit rejected for host and guest.'
    $downHost = '[Campaign] PASS downed host cannot use unlocked exit.'
    $arrival = "[Campaign] PASS alternate route 0/2 $warehouse"
    $original = @($opening,$attempt,$rejectCard,$acceptCard,$locked,$arrival) + $later
    Assert-Shortcut Host $original -Legacy
    Assert-Shortcut Host $original -Reject
    foreach ($role in 'Host','Guest') {
        $events = if ($role -eq 'Host') {
            $attempt,$rejectCard,$downGuest,$acceptCard,$locked,$downHost,$arrival
        } else { $attempt,$rejectCard,$acceptCard,$arrival }
        $lines = @($opening) + $events + $later
        Assert-Shortcut $role $lines
        foreach ($entry in $events) {
            Assert-Shortcut $role ($lines -cne $entry) -Reject
            Assert-Shortcut $role ($lines + $entry) -Reject
        }
        Assert-Shortcut $role ($lines -creplace 'then SecCard_L2','then SecCard_L0') -Reject
        Assert-Shortcut $role ($lines -creplace 'Warehouses','Habs') -Reject
        Assert-Shortcut $role ($lines -creplace 'floor=2','floor=1') -Reject
        $lines[1],$lines[2] = $lines[2],$lines[1]
        Assert-Shortcut $role $lines -Reject
    }
    Write-Host 'PASS completed campaign account checks and ordered shortcut evidence on both peers.'
} finally {
    $target = Get-Item -LiteralPath $slot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $folder -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid shortcut evidence directory.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
