# Read-only evidence for one isolated active-facility host loss.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$Profile,
    [Parameter(Mandatory)][string]$GuestLog,
    [string]$HostLog,
    [switch]$Abrupt
)
$ErrorActionPreference = 'Stop'
$lab = Join-Path (Split-Path -Parent $PSScriptRoot) 'build/lab'
$hub = '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Hub'
$facility = '[Scene] Begin loading new scene extref://footlong.base/SceneDef_Facility'
$level = 'extref://footlong.base/FLevel_Bunker1_UpperReach'
if ($Profile -eq [guid]::Empty) { throw 'Invalid lost host session.' }

function Read-LostHostLog([string]$Role,[string]$Path) {
    $log = Get-Item -LiteralPath $Path
    $root = [IO.Path]::GetFullPath("$lab/Pair$Role")
    $summary = @(Get-Content -LiteralPath "$Path.summary.txt" -TotalCount 3)
    if ($log.DirectoryName -ne [IO.Path]::GetFullPath("$root/logs") -or $log.Name -cnotmatch '^player_\d{8}_\d{6}\.log$' -or
        $summary.Count -ne 3 -or $summary[0] -ne $log.FullName -or
        $summary[1] -cne 'exceptions: 0 (0 distinct)' -or $summary[2] -cne 'no crash') {
        throw "Invalid lost host log or shutdown for $Role."
    }
    $lines = @(Get-Content -LiteralPath $Path)
    if ($lines -match '^\[(Error|Fatal)\s*:\s*Multiplayer by LionManOfGod\]|^\w[\w.]*Exception:|^Can''t add component to object that is being destroyed\.|^\s+at Footlong\.(Throwable\.(Throw|GetFinalThrowVelocity)|VirtualJoint\.ResetToLockedPose|Content\.VisualEffectDef\.ReleasePrefab)\s*\(|^\[Campaign\] Facility Shuffle order=') {
        throw "Invalid lost host runtime for $Role."
    }
    $proof = @($lines -match '^\[(Recomp\] user data folder |Scene\] Begin loading new scene |Facility\] Beginning level generation |Campaign\] Generated |LostHost\])|\[Rejoin\] Saved guest return ticket')
    $guestSide = $Role -eq 'Guest'
    $folder = [IO.Path]::GetFullPath("$root/profiles/$Profile")
    $count = if ($guestSide) { 11 } elseif ($Abrupt) { 8 } else { 9 }
    if ($proof.Count -ne $count -or
        $proof[0] -ne "[Recomp] user data folder (-recomp-userdata): $folder" -or
        $proof[1] -cne $hub -or $proof[2] -cne $facility -or
        $proof[3] -cne "[Facility] Beginning level generation of $level and seed 1662047190. Weather is extref:///" -or
        $proof[4] -cnotmatch ('^' + [regex]::Escape("[Campaign] Generated seed=-2000510018 level=$level ") + 'rooms=[1-9]\d* layout=(?!00000000)[0-9A-F]{8}$') -or
        $proof[5 + [int]$guestSide] -cne "[LostHost] Active role=$Role stage=0 alive=True downed=False") {
        throw "Invalid lost host active facility for $Role."
    }
    if ($guestSide) {
        if ($proof[5] -cnotmatch '^\[Info\s*:\s*Multiplayer by LionManOfGod\] \[Rejoin\] Saved guest return ticket\.$' -or
            $proof[7] -cnotmatch '^\[LostHost\] Reconnecting ms=([1-9]\d{3,4}) alive=True downed=False$' -or
            [int]$Matches[1] -lt 3000 -or [int]$Matches[1] -ge 60000 -or
            $proof[8] -cnotmatch '^\[LostHost\] Timeout ms=([1-9]\d{4,5}) alive=True downed=False$' -or
            [int]$Matches[1] -lt 60000 -or [int]$Matches[1] -ge 120000 -or $proof[9] -cne $hub -or
            $proof[10] -cne '[LostHost] PASS guest Hub ticket=True deaths=0 extraction=False rewards=0') {
            throw 'Invalid lost host guest timeout or Hub result.'
        }
        if ($Abrupt -and @($lines -ceq '[HostLink] PASS original ticket and Rejoin level offered').Count -ne 1) {
            throw 'No guest reconnect offer after abrupt exit.'
        }
        $ticket = Get-Item -LiteralPath "$folder/coop/guest.ticket" -Force
        # The plugin validates the ticket through ForStation. Do not read or print the route key.
        if ($ticket.PSIsContainer -or ($ticket.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $ticket.Length -le 32 -or $ticket.Length -gt 2048 -or (Test-Path -LiteralPath "$folder/coop/guest.ticket.new")) {
            throw 'Invalid lost host retained ticket.'
        }
    } else {
        if ($Abrupt) {
            if ($proof[7] -cne '[LostHost] Ready for abrupt host exit' -or
                $proof[6] -cnotmatch '^\[LostHost\] Account sha256=([A-F0-9]{64})$') {
                throw 'Invalid abrupt host exit or missing account baseline.'
            }
        } elseif ($proof[7] -cne '[LostHost] Silence started' -or
            $proof[8] -cnotmatch '^\[LostHost\] PASS host silent ms=([1-9]\d{4,5}) guests=1 retry=True accepted=False$' -or
            [int]$Matches[1] -lt 70000 -or [int]$Matches[1] -ge 120000 -or
            $proof[6] -cnotmatch '^\[LostHost\] Account sha256=([A-F0-9]{64})$') {
            throw 'Invalid lost host silence or account baseline.'
        }
        $expected = $Matches[1]
        $guestRoot = "$lab/PairGuest/profiles/$Profile/coop"
        $owner = [guid]::new([IO.File]::ReadAllBytes("$guestRoot/player.id"))
        $accounts = @(Get-ChildItem -LiteralPath "$folder/coop/slot-1/guests" -Force -Filter '*.account*' |
            Where-Object { $_.Name -notlike '*.account.bak' })
        if ($owner -eq [guid]::Empty -or $accounts.Count -ne 1 -or
            $accounts[0].Name -cne ($owner.ToString('N') + '.account') -or $accounts[0].PSIsContainer -or
            ($accounts[0].Attributes -band [IO.FileAttributes]::ReparsePoint) -or $accounts[0].Length -lt 28 -or
            (Get-FileHash -LiteralPath $accounts[0].FullName -Algorithm SHA256).Hash -cne $expected -or
            (Get-ChildItem -LiteralPath $guestRoot -Recurse -Force -Filter '*.account*')) {
            throw 'Invalid lost host durable guest account.'
        }
    }
    $proof[4]
}

$peer = Read-LostHostLog Guest $GuestLog
if ($PSBoundParameters.ContainsKey('HostLog')) {
    $leader = Read-LostHostLog Host $HostLog
    if ($peer -cne $leader) { throw 'Invalid lost host layout agreement.' }
}
