# Synthetic profiles only. Neither the game nor an existing save is needed.
$ErrorActionPreference = 'Stop'
$export = Join-Path $PSScriptRoot '../scripts/Export-Coop.ps1'
$lab = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ("coop-export-" + [guid]::NewGuid()))).FullName
try {
    # Check the repository's rules in isolation, independent of local excludes.
    $fixture = [IO.Directory]::CreateDirectory("$lab/checkout").FullName
    git -C $fixture init --quiet
    if ($LASTEXITCODE) { throw 'Cannot create disposable Git checkout.' }
    Copy-Item -LiteralPath "$PSScriptRoot/../.gitignore" -Destination $fixture
    foreach ($name in 'private-backup.zip','support.ZIP','backups/slot.zip.123.tmp',
        'guest.ticket','coop/guest.ticket.hub','coop/guest.ticket.new','coop/guest.ticket.bak','coop/GUEST.TICKET.bak','coop/player.id',
        'coop/slot-1/host/test.account','coop/slot-1/host/test.account.deposit') {
        $rule = git -C $fixture -c core.ignoreCase=false check-ignore -v --no-index -- $name
        if ($LASTEXITCODE -ne 0 -or $rule -notmatch '^\.gitignore:') {
            throw "Private file could be staged by default: $name"
        }
    }
    Write-Host 'PASS repository excludes exports, partial archives, player accounts and return tickets.'
    [IO.Directory]::CreateDirectory("$lab/coop/slot-1/host") | Out-Null
    [IO.Directory]::CreateDirectory("$lab/logs") | Out-Null
    [IO.File]::WriteAllText("$lab/coop/player.id",'private profile')
    [IO.File]::WriteAllText("$lab/coop/slot-1/host/save.account",'private save')
    $secret = 'fixture-secret'
    foreach ($path in @('coop/guest.ticket','coop/guest.ticket.hub','coop/guest.ticket.new','coop/slot-1/host/GUEST.TICKET.bak','logs/guest.ticket')) {
        [IO.File]::WriteAllText("$lab/$path",$secret)
    }
    [IO.File]::WriteAllText("$lab/logs/player_20261220_123456.log","[Rejoin] $secret InvalidOperationException")
    [IO.File]::WriteAllText("$lab/logs/player_20261220_123456.log.summary.txt",$secret)
    foreach ($mode in @('Backup','Support')) {
        $zip = Join-Path $lab "$mode.zip"
        & $export -Mode $mode -Lab $lab -Destination $zip
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $contents = @{}
            foreach ($entry in $archive.Entries) {
                $reader = [IO.StreamReader]::new($entry.Open())
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                if ($entry.FullName -like '*guest.ticket*' -or $text.Contains($secret)) { throw "$mode leaked ticket data." }
                $contents.Add($entry.FullName,$text)
            }
            if ($mode -eq 'Backup') {
                if ($contents.Count -ne 2 -or $contents['coop/player.id'] -ne 'private profile' -or
                    $contents['coop/slot-1/host/save.account'] -ne 'private save') { throw 'Incomplete campaign backup.' }
            } elseif ($contents.Count -ne 1 -or $contents['summary.txt'] -notmatch 'Rejoin=1 .*Errors=1' -or
                $contents['summary.txt'] -match 'private') { throw 'Invalid support summary.' }
        } finally { $archive.Dispose() }
    }
    $rejected = $false
    try { & $export -Mode Backup -Lab $lab -Destination "$lab/Support.zip" } catch { $rejected = $true }
    if (!$rejected -or (Get-ChildItem -LiteralPath $lab -Filter '*.tmp')) { throw 'Unsafe overwrite or leftover staging file.' }
    if ([IO.File]::ReadAllText("$lab/coop/guest.ticket") -ne $secret) { throw 'Source ticket modified.' }
    Write-Host 'PASS private tickets excluded from campaign backups and support diagnostics.'
} finally {
    if ((Split-Path -Parent $lab) -ne [IO.Path]::GetTempPath().TrimEnd('\','/') -or
        (Split-Path -Leaf $lab) -notmatch '^coop-export-[0-9a-f-]{36}$') { throw 'Unexpected fixture path.' }
    Remove-Item -LiteralPath $lab -Recurse -Force
}
