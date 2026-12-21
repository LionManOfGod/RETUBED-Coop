# Read only the local client's status. Never sign in, change routes or edit access rules.
[CmdletBinding()]
param([string]$StatusJson)
$ErrorActionPreference = 'Stop'
if (!$PSBoundParameters.ContainsKey('StatusJson')) {
    $cli = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
    if (!(Test-Path -LiteralPath $cli -PathType Leaf)) { throw 'Install Tailscale for Windows and connect before using -Tailscale.' }
    $json = & $cli status --json
    if ($LASTEXITCODE -ne 0) { throw 'Unable to read Tailscale status.' }
    $StatusJson = $json -join "`n"
}
$status = $StatusJson | ConvertFrom-Json
if ($status.BackendState -ne 'Running') { throw 'Connect Tailscale before launching private co-op.' }
$range = '^100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])\.\d{1,3}\.\d{1,3}$'
$local = @($status.TailscaleIPs | Where-Object { $_ -match $range })
if ($local.Count -ne 1) { throw 'Expected one local Tailscale IPv4 address.' }
$peers = @($status.Peer.PSObject.Properties | ForEach-Object { $_.Value.TailscaleIPs } |
    Where-Object { $_ -match $range -and $_ -ne $local[0] } | Sort-Object -Unique)
if (!$peers.Count) { throw 'No visible Tailscale peers. Connect your friends before launching.' }
[pscustomobject]@{ Address = [ipaddress]$local[0]; Peers = $peers -join ',' }
