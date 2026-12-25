[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Profile,
    [Parameter(Mandatory)][string]$HostLog,
    [Parameter(Mandatory)][string]$GuestLog,
    [switch]$Reopen
)
$ErrorActionPreference = 'Stop'

# Each process has its own clock. Compare the cell across peers, ordering only within each log.
$cell = $null
foreach ($role in 'Host','Guest') {
    $path = if ($role -eq 'Host') { $HostLog } else { $GuestLog }
    $expected = @(
        if ($Reopen) {
            if ($role -eq 'Host') { 'restored threat give=1/3 kills=0/3' }
        } elseif ($role -eq 'Host') {
            'threat container ineligible id='
            'threat tucked priority negative id='
            'threat guest give=1/3 kills=0/3 unpaid id='
        } else {
            'guest retired threat cell id='
        }
        'threat Hub complete'
    )
    $proof = @(Select-String -LiteralPath $path -Pattern '\[Delivery\] PASS .*threat' -CaseSensitive)
    if ($proof.Count -ne $expected.Count) { throw "Invalid threat marker count on $role." }
    for ($i = 0; $i -lt $expected.Count; $i++) {
        $line = $proof[$i].Line -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] ', ''
        $prefix = '[Delivery] PASS ' + $expected[$i]
        if ($expected[$i].EndsWith('id=')) {
            if ($line -cnotmatch ('^' + [regex]::Escape($prefix) + '([1-9][0-9]{0,9})$') -or
                [long]$Matches[1] -gt [uint32]::MaxValue) {
                throw "Invalid threat cell marker on $role at position $i."
            }
            if ($null -eq $cell) { $cell = $Matches[1] }
            if ($Matches[1] -cne $cell) { throw "Invalid threat cell identity on $role." }
        } elseif ($line -cne $prefix) {
            throw "Invalid threat marker on $role at position $i."
        }
    }
}

$project = Split-Path -Parent $PSScriptRoot
$file = "$project/build/lab/PairHost/profiles/$Profile/coop/slot-1/WorkOrders.json.gz"
try {
    $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($stream)
    try { $data = ($reader.ReadToEnd() | ConvertFrom-Json).Data } finally { $reader.Dispose() }
} catch {
    throw "Invalid threat primary checkpoint. $($_.Exception.Message)"
}
& "$PSScriptRoot/VerifyHubNpc.ps1" -Trial threat -HostLog $HostLog -GuestLog $GuestLog -Data $data
$order = 'extref://footlong.base/wo_threatassessment1'
foreach ($field in 'UnlockedWorkOrdersRefs','RunningWorkOrdersRefs','CompletedWorkOrdersRefs') {
    $refs = $data.$field
    $count = if ($field -eq 'CompletedWorkOrdersRefs') { 0 } else { 1 }
    if ($refs -isnot [array] -or @($refs | Where-Object { $_ -isnot [string] }).Count -or
        @($refs -ceq $order).Count -ne $count -or @($refs -eq $order).Count -ne $count) {
        throw "Invalid threat order in $field."
    }
}
foreach ($index in 0,1) {
    $key = "${order}_$index"
    if ($data.CompletedObjectives -isnot [array] -or $data.CompletedObjectives -contains $key) {
        throw "Invalid threat completion state for objective $index."
    }
    foreach ($field in 'ObjectiveProgress','ObjectiveProgressTarget') {
        $required = if ($field -eq 'ObjectiveProgress') { $index } else { 3 }
        $entry = if ($null -ne $data.$field) { $data.$field.PSObject.Properties[$key] }
        if ($null -eq $entry -or $entry.Name -cne $key -or
            ($entry.Value -isnot [long] -and $entry.Value -isnot [int]) -or $entry.Value -ne $required) {
            throw "Invalid threat $field for objective $index."
        }
    }
}
Write-Host 'PASS Threat Assessment 1 remains active with one Give, zero kills and neither objective complete.'
