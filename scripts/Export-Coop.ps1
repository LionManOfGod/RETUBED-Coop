# Run Backup with the game closed. Backups contain private campaign and account data.
# Support emits aggregate diagnostics only. No log text, profile IDs or saves are shared.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Backup','Support')][string]$Mode,
    [Parameter(Mandatory)][string]$Destination,
    [string]$Lab = (Join-Path $PSScriptRoot '../build/lab')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = if ($Mode -eq 'Backup') { 'coop' } else { 'logs' }
$source = Get-Item -LiteralPath (Join-Path $Lab $root) -Force
if (!$source.PSIsContainer -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw "Expected a local $root directory."
}
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if ([IO.Path]::GetExtension($target) -ne '.zip' -or
    $target.StartsWith($source.FullName + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose a new .zip file outside the source directory.'
}

function Add-CampaignFiles([IO.DirectoryInfo]$Folder, [string]$Prefix) {
    foreach ($entry in Get-ChildItem -LiteralPath $Folder.FullName -Force) {
        # Never stage credentials, including interrupted writes and stale copies.
        if ($entry.Name -like 'guest.ticket*') { continue }
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Campaign backups cannot follow links.'
        }
        if ($entry.PSIsContainer) {
            Add-CampaignFiles $entry "$Prefix$($entry.Name)/"
        } else {
            $script:copied = $true
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$entry.FullName,"$Prefix$($entry.Name)") | Out-Null
        }
    }
}

function Add-SupportSummary {
    $logs = @(Get-ChildItem -LiteralPath $source.FullName -File | Where-Object {
        $_.Name -match '^player_[0-9]{8}_[0-9]{6}\.log$' -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    } | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 3)
    if (!$logs.Count) { throw 'No co-op player logs found.' }
    $writer = [IO.StreamWriter]::new($archive.CreateEntry('summary.txt').Open())
    try {
        $writer.WriteLine('Multiplayer by LionManOfGod diagnostics, newest session first')
        foreach ($log in $logs) {
            $counts = [ordered]@{ Campaign=0; Rejoin=0; Disconnect=0; Orders=0; Errors=0 }
            foreach ($line in [IO.File]::ReadLines($log.FullName)) {
                if ($line -match '^\[(Campaign|Rejoin|Disconnect|Orders)\]') { $counts[$Matches[1]]++ }
                if ($line -match '\b(?:Error|[A-Za-z]*Exception)\b') { $counts.Errors++ }
            }
            $writer.WriteLine(($counts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ')
        }
    } finally { $writer.Dispose() }
}

$temp = "$target.$([guid]::NewGuid().ToString('N')).tmp"
$archive = [IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create)
try {
    try {
        if ($Mode -eq 'Backup') {
            $script:copied = $false
            Add-CampaignFiles $source 'coop/'
            if (!$script:copied) { throw 'No campaign data to back up.' }
        } else { Add-SupportSummary }
    } finally { $archive.Dispose() }
    [IO.File]::Move($temp,$target)
} finally { [IO.File]::Delete($temp) }
