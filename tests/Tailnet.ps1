# Exercise the launcher with synthetic output. No Tailscale login or network needed.
$ErrorActionPreference = 'Stop'
$resolve = Join-Path $PSScriptRoot '../scripts/Resolve-Tailnet.ps1'
$status = @{
    BackendState = 'Running'
    TailscaleIPs = @('100.64.0.1', 'fd7a:115c:a1e0::1')
    Peer = @{
        'nodekey:one' = @{ TailscaleIPs = @('100.66.3.4', 'fd7a:115c:a1e0::2') }
        'nodekey:two' = @{ TailscaleIPs = @('100.127.255.255', '192.168.0.3') }
    }
}
function Read-TrialNetwork {
    & $resolve -StatusJson ($status | ConvertTo-Json -Depth 6)
}
function Assert-Unavailable {
    try { Read-TrialNetwork | Out-Null } catch { return }
    throw 'Expected the launcher to reject unavailable networking.'
}
$network = Read-TrialNetwork
if ($network.Address.ToString() -ne '100.64.0.1' -or $network.Peers -ne '100.127.255.255,100.66.3.4') {
    throw 'Unexpected network selection.'
}
$status.BackendState = 'NeedsLogin'
Assert-Unavailable
$status.BackendState = 'Running'
$status.TailscaleIPs = @('100.128.0.1')
Assert-Unavailable
$status.TailscaleIPs = @('100.64.0.1')
$status.Peer = @{}
Assert-Unavailable
Write-Host 'PASS Tailscale address selection, inactive client and missing peer rejection'
