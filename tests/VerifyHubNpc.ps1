# Both delivery fixtures start with a locked guest. The host's saved rescue
# flag must explain why the NPC is available on both sides of the restart.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('threat','TA2')][string]$Trial,
    [Parameter(Mandatory)][string]$HostLog,
    [Parameter(Mandatory)][string]$GuestLog,
    [Parameter(Mandatory)]$Data
)
$ErrorActionPreference = 'Stop'
$key = 'extref://footlong.base/FacilityFlag/CannedMeat'
if ($null -eq $Data.CoopFlags) { throw "Invalid $Trial rescue flags." }
$entry = $Data.CoopFlags.PSObject.Properties[$key]
if ($null -eq $entry -or $entry.Name -cne $key -or
    ($entry.Value -isnot [int] -and $entry.Value -isnot [long]) -or $entry.Value -ne 2) {
    throw "Invalid $Trial rescue flag."
}
foreach ($role in 'Host','Guest') {
    $path = if ($role -eq 'Host') { $HostLog } else { $GuestLog }
    $expected = if ($role -eq 'Host') { '[HubNPC] PASS host visible with rescue flag 2' }
                else { '[HubNPC] PASS guest visible with local rescue locked' }
    $events = @(Select-String -LiteralPath $path -Pattern '\[HubNPC\] PASS','\[Delivery\] PASS .*(?:TA2|threat)')
    if ($events.Count -lt 2 -or $events[0].Line -cne $expected -or
        @($events | Where-Object { $_.Line -match '\[HubNPC\] PASS' }).Count -ne 1) {
        throw "Invalid $Trial visibility evidence on $role."
    }
}
