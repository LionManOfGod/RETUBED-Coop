[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Profile,
    [Parameter(Mandatory)][string]$HostLog,
    [Parameter(Mandatory)][string]$GuestLog,
    [switch]$Reopen
)
$ErrorActionPreference = 'Stop'
if ($Profile -eq [guid]::Empty) { throw 'Invalid TA2 profile.' }

# The launcher validates log freshness, session, role and process status.
# Compare ordered evidence within each log and IDs across both logs.
function Read-TwoMarkers([string]$Path) {
    foreach ($line in Select-String -LiteralPath $Path -Pattern '\[Delivery\] PASS .*?(?:TA2|threat)') {
        $line.Line -creplace '^\[Info\s+:Multiplayer by LionManOfGod\] ', ''
    }
}
$server = @(Read-TwoMarkers $HostLog)
$client = @(Read-TwoMarkers $GuestLog)
$complete = '[Delivery] PASS threat Hub complete'
if ($Reopen) {
    if ($server.Count -ne 2 -or $client.Count -ne 1 -or $server[0] -cne '[Delivery] PASS TA2 restored both completed' -or
        $server[1] -cne $complete -or $client[0] -cne $complete) { throw 'Invalid TA2 restored delivery evidence.' }
} else {
    if ($server.Count -ne 4 -or $client.Count -ne 3 -or
        $server[-1] -cne $complete -or $client[-1] -cne $complete) {
        throw 'Invalid TA2 marker count or Hub completion.'
    }

    if ($server[2] -cnotmatch '^\[Delivery\] PASS TA2 paid pistol=([1-9][0-9]{0,9}) shotgun=([1-9][0-9]{0,9}) spare=([1-9][0-9]{0,9}) xp=100 each$') {
        throw 'Invalid TA2 payment marker.'
    }
    $pistol,$shotgun,$spare = $Matches[1],$Matches[2],$Matches[3]
    if ($pistol -eq $shotgun -or $pistol -eq $spare -or $shotgun -eq $spare -or
        [long]$pistol -gt [uint32]::MaxValue -or [long]$shotgun -gt [uint32]::MaxValue -or
        [long]$spare -gt [uint32]::MaxValue) {
        throw 'Invalid TA2 cell identity.'
    }
    if ($server[0] -cne "[Delivery] PASS TA2 partial pistol=$pistol held shotgun=$shotgun progress=1/0 unpaid" -or
        $server[1] -cne "[Delivery] PASS TA2 repeat negative spare=$spare held shotgun=$shotgun" -or
        $client[0] -cne "[Delivery] PASS TA2 retired pistol=$pistol held shotgun=$shotgun" -or
        $client[1] -cne "[Delivery] PASS TA2 retired shotgun=$shotgun kept spare=$spare") {
        throw 'Invalid TA2 delivery order, attribution or retirement.'
    }
}

$project = Split-Path -Parent $PSScriptRoot
$file = "$project/build/lab/PairHost/profiles/$Profile/coop/slot-1/WorkOrders.json.gz"
try {
    $stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead($file),[IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($stream)
    try { $data = ($reader.ReadToEnd() | ConvertFrom-Json).Data } finally { $reader.Dispose() }
} catch {
    throw "Invalid TA2 primary checkpoint. $($_.Exception.Message)"
}

& "$PSScriptRoot/VerifyHubNpc.ps1" -Trial TA2 -HostLog $HostLog -GuestLog $GuestLog -Data $data

function Assert-TwoCompletion([string]$Field,[string]$Key) {
    $refs = $data.$Field
    if ($refs -isnot [array] -or @($refs | Where-Object { $_ -isnot [string] }).Count -or
        @($refs -ceq $Key).Count -ne 1 -or @($refs -eq $Key).Count -ne 1) {
        throw "Invalid TA2 completion in $Field for $Key."
    }
}
# A completed story can retain its old RunningWorkOrdersRefs entry. The
# native fixture checks removal from the live list before the paid marker.
$order = 'extref://footlong.base/wo_threatassessment2'
Assert-TwoCompletion 'CompletedWorkOrdersRefs' $order
foreach ($index in 0,1) {
    $key = $order + '_' + $index
    Assert-TwoCompletion 'CompletedObjectives' $key
    foreach ($field in 'ObjectiveProgress','ObjectiveProgressTarget') {
        $entry = if ($null -ne $data.$field) { $data.$field.PSObject.Properties[$key] }
        if ($null -eq $entry -or $entry.Name -cne $key -or
            ($entry.Value -isnot [long] -and $entry.Value -isnot [int]) -or $entry.Value -ne 1) {
            throw "Invalid TA2 $field for objective $index."
        }
    }
}
if ($Reopen) { Write-Host 'PASS TA2 restored both completed without another handoff.'; return }
Write-Host "PASS TA2 pistol=$pistol shotgun=$shotgun retained spare=$spare and both objectives complete."
