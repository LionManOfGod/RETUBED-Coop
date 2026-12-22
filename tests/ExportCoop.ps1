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
        'coop/slot-1/host/test.account','coop/slot-1/host/test.account.deposit','coop/slot-1/campaign.id',
        'coop/slot-1/guests/test.account.extract','coop/slot-1/guests/test.account.deposit.new',
        'coop/personal/scope.owner.uploads','coop/personal/scope.owner.uploads.new') {
        $rule = git -C $fixture -c core.ignoreCase=false check-ignore -v --no-index -- $name
        if ($LASTEXITCODE -ne 0 -or $rule -notmatch '^\.gitignore:') {
            throw "Private file could be staged by default: $name"
        }
    }
    Write-Host 'PASS repository excludes exports, partial archives, player accounts and return tickets.'
    [IO.Directory]::CreateDirectory("$lab/coop/slot-1/host") | Out-Null
    [IO.Directory]::CreateDirectory("$lab/coop/personal") | Out-Null
    [IO.Directory]::CreateDirectory("$lab/logs") | Out-Null
    [IO.File]::WriteAllText("$lab/coop/player.id",'private profile')
    [IO.File]::WriteAllText("$lab/coop/slot-1/host/save.account",'private save')
    $scope = [guid]::NewGuid().ToString('N')
    $owner = [guid]::NewGuid().ToString('N')
    $buyer = "coop/slot-1/guests/$owner.account"
    [void][IO.Directory]::CreateDirectory("$lab/coop/slot-1/guests")
    [IO.File]::WriteAllText("$lab/$buyer",'private buyer')
    [IO.File]::WriteAllText("$lab/$buyer.extract",'private staged purchase')
    [IO.File]::WriteAllText("$lab/$buyer.deposit",'private DEP2 decision')
    $uploads = "coop/personal/$scope.$owner.uploads"
    $blueprint = 'extref://fixture/Item/UploadCanary'
    [IO.File]::WriteAllText("$lab/coop/slot-1/campaign.id",$scope)
    [IO.File]::WriteAllText("$lab/$uploads",$blueprint)
    $secret = 'fixture-secret'
    foreach ($path in @('coop/guest.ticket','coop/guest.ticket.hub','coop/guest.ticket.new','coop/slot-1/host/GUEST.TICKET.bak','logs/guest.ticket')) {
        [IO.File]::WriteAllText("$lab/$path",$secret)
    }
    [IO.File]::WriteAllText("$lab/logs/player_20261220_123456.log",
        "[Rejoin] $secret InvalidOperationException`n[Campaign] campaign.id=$scope`n[VendOS] $uploads UploadedItems=$blueprint")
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
                if ($contents.Count -ne 7 -or $contents['coop/player.id'] -ne 'private profile' -or
                    $contents[$buyer] -cne 'private buyer' -or $contents["$buyer.extract"] -cne 'private staged purchase' -or
                    $contents["$buyer.deposit"] -cne 'private DEP2 decision' -or
                    $contents['coop/slot-1/campaign.id'] -cne $scope -or $contents[$uploads] -cne $blueprint -or
                    $contents['coop/slot-1/host/save.account'] -ne 'private save') { throw 'Incomplete campaign backup.' }
            } else {
                if ($contents.Count -ne 1 -or $contents['summary.txt'] -notmatch 'Campaign=1 Rejoin=1 .*Errors=1') {
                    throw 'Invalid support summary.'
                }
                foreach ($field in 'private','campaign.id','.uploads','UploadedItems',$owner,$scope,$blueprint) {
                    if ($contents['summary.txt'].Contains($field)) { throw 'Support summary leaked personal data.' }
                }
            }
        } finally { $archive.Dispose() }
    }
    $rejected = $false
    try { & $export -Mode Backup -Lab $lab -Destination "$lab/Support.zip" } catch { $rejected = $true }
    if (!$rejected -or (Get-ChildItem -LiteralPath $lab -Filter '*.tmp')) { throw 'Unsafe overwrite or leftover staging file.' }
    if ([IO.File]::ReadAllText("$lab/coop/guest.ticket") -ne $secret) { throw 'Source ticket modified.' }
    Write-Host 'PASS private tickets excluded from campaign backups and support diagnostics.'
    Write-Host 'PASS campaign identity and personal VendOS uploads included only in private backups.'
} finally {
    if ((Split-Path -Parent $lab) -ne [IO.Path]::GetTempPath().TrimEnd('\','/') -or
        (Split-Path -Leaf $lab) -notmatch '^coop-export-[0-9a-f-]{36}$') { throw 'Unexpected fixture path.' }
    Remove-Item -LiteralPath $lab -Recurse -Force
}
