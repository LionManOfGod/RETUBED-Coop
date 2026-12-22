[CmdletBinding()]
param(
    [ValidateCount(2,2)][ValidatePattern('^player_\d{8}_\d{6}\.log$')][string[]]$ReplayLogs
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$lab = "$project/build/lab"
. "$PSScriptRoot/SoloGuard.ps1"

if (!$PSBoundParameters.ContainsKey('ReplayLogs')) {
    $sessionId = [guid]::NewGuid()
    $known = @{}
    foreach ($side in 'Host','Guest') {
        $location = "$lab/Pair$side"
        if (Test-Path -LiteralPath "$location/profiles/$sessionId") { throw 'Primer profile already exists.' }
        if (Test-Path -LiteralPath "$location/logs") {
            foreach ($log in Get-ChildItem -LiteralPath "$location/logs" -File -Filter 'player_*.log') {
                $known[$log.FullName] = $true
            }
        }
    }
    $roots = @(Get-SoloRoots -InstallRoot (Split-Path -Parent (Split-Path -Parent $project)))
    $prior = @{}
    $settings = @{
        RETUBED_COOP_TRIAL_SEED = '-2000510018'
        RETUBED_COOP_TRIAL_DISCONNECT = '1'
        RETUBED_COOP_TRIAL_GUN_GRID = '1'
        RETUBED_COOP_TRIAL_HARNESS = '1'
        RETUBED_COOP_TRIAL_DRAW_TETHER = '1'
        RETUBED_COOP_TRIAL_PRIMER_SWAP = '1'
    }
    try {
        foreach ($entry in Get-ChildItem Env:) {
            if ($entry.Name -like 'RETUBED_COOP_TRIAL_*' -or
                $entry.Name -in 'RETUBED_COOP_TRADE_INTERRUPT','RETUBED_COOP_PURCHASE_LAB') {
                $prior[$entry.Name] = $entry.Value
                [Environment]::SetEnvironmentVariable($entry.Name,[NullString]::Value)
            }
        }
        foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,$settings[$key]) }
        Invoke-SoloGuard -Roots $roots -Action {
            & "$project/scripts/Start-Hub.ps1" -Pair -Campaign -Session $sessionId
        }
    } finally {
        foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        foreach ($key in $prior.Keys) { [Environment]::SetEnvironmentVariable($key,$prior[$key]) }
    }
} elseif (!$ReplayLogs) { throw 'Supply paired archived filenames in host and guest order.' }

$proof = @{}
foreach ($side in 'Host','Guest') {
    $root = [IO.Path]::GetFullPath("$lab/Pair$side")
    if ($ReplayLogs) {
        $log = Get-Item -LiteralPath (Join-Path "$root/logs" $ReplayLogs[[int]($side -eq 'Guest')])
    } else {
        $fresh = @(Get-ChildItem -LiteralPath "$root/logs" -File -Filter 'player_*.log' |
            Where-Object { !$known.ContainsKey($_.FullName) })
        if ($fresh.Count -ne 1) { throw "Expected exactly one fresh $side log." }
        $log = $fresh[0]
    }
    $summary = @(Get-Content -LiteralPath "$($log.FullName).summary.txt" -TotalCount 3)
    $lines = @(Get-Content -LiteralPath $log.FullName)
    $marker = @($lines -match '^\[Recomp\] user data folder ')
    $prefix = "[Recomp] user data folder (-recomp-userdata): $root\profiles\"
    if ($log.Name -cnotmatch '^player_\d{8}_\d{6}\.log$' -or $summary.Count -ne 3 -or
        $summary[0] -ne $log.FullName -or $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash' -or
        $marker.Count -ne 1 -or $marker[0] -notmatch ('^'+[regex]::Escape($prefix)+'([a-f0-9-]{36})$') -or
        @($lines -match '^\[(Error|Fatal)\s*:\s*RETUBED Co-op\]|^\[Disconnect\] Declined gear drop|^Can''t add component to object that is being destroyed\.').Count -or
        @($lines -match 'PASS campaign layout agreement and facility tracking').Count -ne 1 -or
        @($lines -match 'PASS Hub capture with independent desktop peer').Count -ne 1) { throw "Invalid $side primer evidence." }
    $id = [guid]::ParseExact($marker[0].Substring($prefix.Length),'D')
    if ($ReplayLogs -and $side -eq 'Host') { $sessionId = $id }
    if ($id -eq [guid]::Empty -or $sessionId -ne $id) { throw 'Mismatched primer pair.' }
    $layout = @($lines -cmatch '^\[Campaign\] Generated ')
    if ($layout.Count -ne 1 -or $layout[0] -cnotmatch '^\[Campaign\] Generated seed=-2000510018 level=extref://footlong.base/FLevel_Bunker1_UpperReach rooms=[1-9]\d* layout=(?!00000000)[0-9A-F]{8}$' -or
        ($side -eq 'Guest' -and $layout[0] -cne $hostLayout)) { throw 'Invalid primer campaign layout.' }
    $hostLayout = $layout[0]
    $proof[$side] = $lines
    Write-Host "$side $($log.Name)"
}
$sent = @($proof.Guest -cmatch '^\[Primers\]')
$drop = @($proof.Host -cmatch '^\[Primers\]')
if ($sent.Count -ne 3 -or $drop.Count -ne 1 -or
    $sent[0] -cnotmatch '^\[Primers\] original gun=(-?[1-9]\d*) mag=(-?[1-9]\d*) order=LLS$') {
    throw 'Invalid original primer order or repeated event.'
}
$gunSeed = [int]$Matches[1]
$magSeed = [int]$Matches[2]
$identity = "gun=$gunSeed mag=$magSeed"
$spent = @($proof.Guest -match '^\[Spent\]')
if (@($proof.Host -match '^\[Spent\]').Count -or
    ((!$ReplayLogs -or $spent.Count) -and
        ($spent.Count -ne 1 -or
         $spent[0] -cne "[Spent] PASS roundtrip $identity chamber=spent order=LLS shots=0 original=live" -or
         [Array]::IndexOf($proof.Guest,$spent[0]) -ge [Array]::IndexOf($proof.Guest,$sent[0])))) {
    throw 'Invalid spent chamber roundtrip.'
}
$spawn = @($proof.Host -cmatch '^\[Disconnect\] Restored personal M1911A1 seed=')
$publish = @($proof.Guest -cmatch '^\[Disconnect\] Sent personal pistol index=')
$draw = '[Disconnect] PASS drawn tether mode=1 index=25'
$deadline = '[Disconnect] PASS retained avatar and released physical belt item at 30 seconds.'
if ($sent[1] -cne "[Primers] offline $identity order=SLL" -or
    $sent[2] -cne "[Primers] PASS retained $identity order=SLL" -or
    $drop[0] -cne "[Primers] PASS dropped $identity order=LLS" -or
    $spawn.Count -ne 1 -or $spawn[0] -cnotmatch "^\[Disconnect\] Restored personal M1911A1 seed=$gunSeed chamber=[1-9]\d* rounds=3 mounts=1$" -or
    $publish.Count -ne 1 -or $publish[0] -cnotmatch "^\[Disconnect\] Sent personal pistol index=\d+ seed=$gunSeed$" -or
    @($proof.Guest -ceq $draw).Count -ne 1 -or
    [Array]::IndexOf($proof.Host,$spawn[0]) -ge [Array]::IndexOf($proof.Host,$drop[0]) -or
    [Array]::IndexOf($proof.Host,$drop[0]) -ge [Array]::IndexOf($proof.Host,$deadline) -or
    [Array]::IndexOf($proof.Guest,$sent[0]) -ge [Array]::IndexOf($proof.Guest,$publish[0]) -or
    [Array]::IndexOf($proof.Guest,$sent[0]) -ge [Array]::IndexOf($proof.Guest,$draw) -or
    [Array]::IndexOf($proof.Guest,$draw) -ge [Array]::IndexOf($proof.Guest,$sent[1]) -or
    [Array]::IndexOf($proof.Guest,$publish[0]) -ge [Array]::IndexOf($proof.Guest,$sent[1]) -or
    @($proof.Guest -ceq '[Disconnect] PASS removed guest pistol assembly.').Count -ne 1 -or
    [Array]::IndexOf($proof.Guest,$sent[1]) -ge [Array]::IndexOf($proof.Guest,'[Disconnect] PASS removed guest pistol assembly.') -or
    [Array]::IndexOf($proof.Guest,$sent[2]) -le [Array]::IndexOf($proof.Guest,'[Disconnect] PASS removed guest pistol assembly.') -or
    @($proof.Host -ceq $deadline).Count -ne 1) {
    throw 'Primer order, native drop, removal or same-seed survivor mismatch.'
}
Write-Host "PASS original LLS on host, replacement SLL on guest, $identity profile=$sessionId"
