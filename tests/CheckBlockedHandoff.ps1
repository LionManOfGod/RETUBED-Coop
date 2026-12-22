# One blocked reader of a disposable two-coin interruption. Never run the writer here.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$ResumeFixture)
$ErrorActionPreference = 'Stop'
if ($ResumeFixture -eq [guid]::Empty) { throw 'Invalid ATM source ID.' }
. "$PSScriptRoot/SoloGuard.ps1"
$project = Split-Path -Parent $PSScriptRoot
$install = Split-Path -Parent (Split-Path -Parent $project)
$lab = [IO.Path]::GetFullPath("$project/build/lab")
if ($env:RETUBED_ROOT -and (Resolve-Path -LiteralPath $env:RETUBED_ROOT).Path -ne $install) {
    throw 'Invalid ATM install root.'
}

# Reject linked ancestors before enumerating even one entry. Include every file and
# empty directory in the original pair, including tickets excluded from the clone.
function Assert-AtmDirectory([string]$Path) {
    $current = [IO.Path]::GetPathRoot($Path)
    foreach ($part in $Path.Substring($current.Length).Split([IO.Path]::DirectorySeparatorChar)) {
        $current = [IO.Path]::Combine($current,$part)
        $attrs = [IO.File]::GetAttributes($current)
        if (($attrs -band [IO.FileAttributes]::ReparsePoint) -or !($attrs -band [IO.FileAttributes]::Directory)) {
            throw 'Unsafe ATM lab path.'
        }
    }
}

function Get-AtmManifest([guid]$Id) {
    $pending = [Collections.Generic.Stack[string]]::new()
    foreach ($relative in "PairHost/profiles/$Id","PairGuest/profiles/$Id","purchase-$Id") {
        $root = [IO.Path]::GetFullPath("$lab/$relative")
        Assert-AtmDirectory $root
        $pending.Push($root)
    }
    while ($pending.Count) {
        foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($pending.Pop())) {
            $attrs = [IO.File]::GetAttributes($path)
            if ($attrs -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe ATM lab entry.' }
            if ($attrs -band [IO.FileAttributes]::Directory) {
                $pending.Push($path)
                "dir $path"
            } else {
                $stream = [IO.File]::OpenRead($path)
                try { "$((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash) $path" }
                finally { $stream.Dispose() }
            }
        }
    }
}

function Get-AtmFolders {
    foreach ($root in "$lab/PairHost/profiles","$lab/PairGuest/profiles",$lab) {
        foreach ($entry in Get-ChildItem -LiteralPath $root -Force) {
            if ($root -ne $lab -or $entry.Name -like 'purchase-*') { $entry.FullName }
        }
    }
}

function Assert-AtmFiles([string]$Folder,[string[]]$Names) {
    $files = @(Get-ChildItem -LiteralPath $Folder -Force)
    if ($files.Count -ne $Names.Count -or @($files | Where-Object { $_.PSIsContainer -or $_.Name -cnotin $Names }).Count) {
        throw 'Invalid ATM file set.'
    }
}

function Read-AtmMarker([string]$Path) {
    [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($Path))
}

function Get-AtmSource([guid]$Id) {
    $proof = "$lab/purchase-$Id"
    $slot = "$lab/PairHost/profiles/$Id/coop/slot-1"
    Assert-AtmFiles $proof @('committed')
    $commit = Read-AtmMarker "$proof/committed"
    if ($commit -cnotmatch '\A([a-f0-9]{32}),([a-f0-9]{32}) 2947660260\z') { throw 'Invalid ATM source proof.' }
    $ids = [Collections.Generic.HashSet[guid]]::new()
    if (!$ids.Add([guid]$Matches[1]) -or !$ids.Add([guid]$Matches[2]) -or $ids.Contains([guid]::Empty)) {
        throw 'Invalid ATM receipt IDs.'
    }
    $stock = [IO.BinaryReader]::new([IO.File]::OpenRead("$slot/stores.bin"))
    try {
        if ($stock.BaseStream.Length -ne 140 -or $stock.ReadUInt32() -ne 0x334B5453 -or
            $stock.ReadInt32() -ne 0 -or $stock.ReadInt32() -ne 2) { throw 'Invalid ATM source stock.' }
        $outlet = $null
        while ($ids.Count) {
            $receipt = [guid]::new($stock.ReadBytes(16))
            $key = $stock.ReadString()
            if (!$ids.Remove($receipt) -or $key -cnotmatch '\Aatm/[A-F0-9]{8}/50\z' -or
                ($outlet -and $outlet -cne $key) -or $stock.ReadUInt32() -ne 2947660260 -or
                $stock.ReadBytes(28).Length -ne 28) { throw 'Invalid ATM source receipt.' }
            $outlet = $key
        }
    } finally { $stock.Dispose() }
    $commit
}

function Read-AtmBytes([string]$Path) {
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($Path))
}

function Get-AtmAccounts([guid]$Id,[switch]$Source) {
    & "$PSScriptRoot/VerifyRestartAccounts.ps1" -Profile $Id | Out-Host
    $slot = "$lab/PairHost/profiles/$Id/coop/slot-1"
    $pair = @{ Campaign=(Read-AtmBytes "$slot/campaign.id") }
    foreach ($role in 'Host','Guest') {
        $owner = [guid]::new([IO.File]::ReadAllBytes("$lab/Pair$role/profiles/$Id/coop/player.id"))
        $folder = if ($role -eq 'Host') { 'host' } else { 'guests' }
        $name = $owner.ToString('N') + '.account'
        Assert-AtmFiles "$slot/$folder" @($name,"$name.bak")
        $path = "$slot/$folder/$name"
        $bytes = [IO.File]::ReadAllBytes($path)
        if ($bytes.Length -lt 28 -or ($Source -and [BitConverter]::ToInt32($bytes,20) -ne 0)) {
            throw 'Invalid ATM initial balance.'
        }
        $pair[$role] = $owner
        # Construct the entire expected post-contact account image in memory.
        if ($Source -and $role -eq 'Host') {
            $pair["$role.bak"] = [Convert]::ToBase64String($bytes)
            [BitConverter]::GetBytes([int]50).CopyTo($bytes,20)
        } else {
            $pair["$role.bak"] = Read-AtmBytes "$path.bak"
        }
        $pair["$role.account"] = [Convert]::ToBase64String($bytes)
    }
    $pair
}

function Assert-AtmResult([guid]$Id,$Expected,[string]$Commit,[string]$Stock) {
    $null = Get-AtmManifest $Id
    $actual = Get-AtmAccounts $Id
    foreach ($key in $Expected.Keys) {
        if ($actual[$key] -cne $Expected[$key]) { throw 'Invalid ATM account or backup.' }
    }
    $file = "$lab/PairHost/profiles/$Id/coop/slot-1/stores.bin"
    # Empty STK1 (four magic bytes and zero shops), with both former receipts in the backup.
    if ((Read-AtmBytes $file) -cne 'U1RLMQAAAAA=' -or (Read-AtmBytes "$file.bak") -cne $Stock) {
        throw 'Invalid ATM collected stock.'
    }
    $proof = "$lab/purchase-$Id"
    Assert-AtmFiles $proof @('committed','observed','blocked','finished')
    [uint32]$coin = 0
    if ((Read-AtmMarker "$proof/committed") -cne $Commit -or
        (Read-AtmMarker "$proof/observed") -cne '2947660260' -or
        (Read-AtmMarker "$proof/finished") -cne 'seen' -or
        (Read-AtmMarker "$proof/blocked") -cnotmatch '\A([1-9][0-9]{0,9}) 2947660260\z' -or
        ![uint32]::TryParse($Matches[1],[ref]$coin)) { throw 'Invalid ATM blocked proof.' }
}

$roots = @(Get-SoloRoots -InstallRoot $install) + @("$lab/PairHost/userdata","$lab/PairGuest/userdata")
$prior = @{}
$plugin = [IO.File]::Open("$project/build/RetubedCoop.dll",'Open','Read','Read')
try {
    foreach ($entry in Get-ChildItem Env:) {
        if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
            $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
            $prior[$entry.Name] = $entry.Value
            [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
        }
    }
    $source = @(Get-AtmManifest $ResumeFixture)
    try {
        $commit = Get-AtmSource $ResumeFixture
        $stock = Read-AtmBytes "$lab/PairHost/profiles/$ResumeFixture/coop/slot-1/stores.bin"
        $expected = Get-AtmAccounts $ResumeFixture -Source
        $before = @(Get-AtmFolders)
        $result = @{}
        Invoke-SoloGuard -Roots $roots -Action {
            & "$PSScriptRoot/StoreRestart.ps1" -Handoff -BlockedHandoff -ResumeFixture $ResumeFixture -BundleResult $result
        }
        [guid]$fresh = [guid]::Empty
        if ($result.Fixture -ne $ResumeFixture -or ![guid]::TryParse([string]$result.Recovered,[ref]$fresh) -or
            $fresh -in [guid]::Empty,$ResumeFixture) {
            throw 'Invalid ATM reader ID.'
        }
        $created = @(Get-AtmFolders | Where-Object { $_ -notin $before })
        $wanted = @("PairHost/profiles/$fresh","PairGuest/profiles/$fresh","purchase-$fresh") |
            ForEach-Object { [IO.Path]::GetFullPath("$lab/$_") }
        if ($created.Count -ne 3 -or (Compare-Object $wanted $created -CaseSensitive)) {
            throw 'Invalid ATM reader directories.'
        }
        Assert-AtmResult $fresh $expected $commit $stock
    } finally {
        if (Compare-Object $source @(Get-AtmManifest $ResumeFixture) -CaseSensitive) { throw 'ATM source changed.' }
    }
    Write-Host 'PASS blocked ATM handoff from one unchanged interruption.'
} finally {
    $plugin.Dispose()
    foreach ($name in $prior.Keys) { [Environment]::SetEnvironmentVariable($name,$prior[$name]) }
}
