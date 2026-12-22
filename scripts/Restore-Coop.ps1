# Restore a trusted Export-Coop backup with the game closed. Never merge saves.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Backup,
    [string]$Lab = (Join-Path $PSScriptRoot '../build/lab'),
    [ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedSha256
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$file = Get-Item -LiteralPath $Backup -Force
if ($file.PSIsContainer -or $file.Extension -ne '.zip') { throw 'Choose a private campaign backup ZIP.' }
$parent = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Lab)
$destination = Join-Path $parent 'coop'
if (Test-Path -LiteralPath $destination) { throw 'The coop destination already exists. Use a fresh lab directory.' }

$inputFile = [IO.File]::Open($file.FullName,'Open','Read','Read')
try {
    if ($ExpectedSha256) {
        if ((Get-FileHash -InputStream $inputFile -Algorithm SHA256).Hash -ne $ExpectedSha256) {
            throw 'The backup does not match the recorded SHA-256.'
        }
        $inputFile.Position = 0
    }
    $archive = [IO.Compression.ZipArchive]::new($inputFile,'Read',$true)
    try {
        $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $total = 0L
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            if (!$name.StartsWith('coop/',[StringComparison]::Ordinal) -or !$names.Add($name)) {
                throw 'Unexpected root or duplicate backup entry.'
            }
            foreach ($part in $name.Split('/')) {
                if ($part -notmatch '^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$' -or $part.EndsWith('.') -or
                    $part -like 'guest.ticket*' -or $part -match '^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)') {
                    throw 'Invalid backup path or private room ticket.'
                }
            }
            if ($entry.Length -gt 2GB - $total -or $names.Count -gt 100000) {
                throw 'Campaign backup exceeds the restore limit of 2 GiB or 100,000 entries.'
            }
            $total += $entry.Length
        }
        $identity = $archive.GetEntry('coop/player.id')
        if (!$identity -or $identity.Length -ne 16) { throw 'Missing or invalid co-op identity.' }
        $folder = [IO.Directory]::CreateDirectory($parent)
        if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Choose a local lab directory.' }
        $stage = Join-Path $folder.FullName ('restore-' + [guid]::NewGuid().ToString('N'))
        $temp = New-Item -ItemType Directory -Path $stage
        try {
            foreach ($entry in $archive.Entries) {
                $path = Join-Path $temp.FullName $entry.FullName.Substring(5)
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$path,$false)
                if ([IO.FileInfo]::new($path).Length -ne $entry.Length) { throw 'Incomplete backup entry.' }
            }
            if ([guid]::new([IO.File]::ReadAllBytes((Join-Path $stage 'player.id'))) -eq [guid]::Empty) {
                throw 'Empty co-op identity.'
            }
            [IO.Directory]::Move($stage,$destination)
            Write-Host "Restored $($names.Count) campaign files to $destination"
        } finally {
            if ((Split-Path -Parent $stage) -ne $folder.FullName.TrimEnd('\','/') -or
                (Split-Path -Leaf $stage) -notmatch '^restore-[0-9a-f]{32}$') { throw 'Unexpected restore staging path.' }
            if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
        }
    } finally { $archive.Dispose() }
} finally { $inputFile.Dispose() }
