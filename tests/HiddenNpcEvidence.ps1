# Run only a copy of CheckHiddenNpc with a synthetic guard, plugin and launcher.
$ErrorActionPreference = 'Stop'
$parent = [IO.Directory]::CreateDirectory((Join-Path (Split-Path -Parent $PSScriptRoot) 'build'))
$name = 'hidden-npc-' + [guid]::NewGuid().ToString('N')
$sandboxRoot = (New-Item -ItemType Directory -Path (Join-Path $parent.FullName $name)).FullName
$inherited = @{
    RETUBED_ROOT = $sandboxRoot
    RETUBED_COOP_TRIAL_GIVE = 'threat2-read'
    RETUBED_COOP_TRIAL_SEED = '42'
    RETUBED_COOP_TRIAL_REJOIN = 'read'
    RETUBED_COOP_TRIAL_UNKNOWN_TEST = 'stale'
    RETUBED_COOP_TRADE_INTERRUPT = 'stale'
    RETUBED_COOP_PURCHASE_LAB = 'stale'
    RETUBED_COOP_SESSION = [guid]::NewGuid().ToString()
}
$previous = @{}
$seen = [Collections.Generic.HashSet[guid]]::new()

function Test-HiddenWrapper([string]$Fault,[string]$Reject) {
    $steps = [Collections.Generic.List[string]]::new()
    $output = [Collections.Generic.List[string]]::new()
    $failure = $null
    try { & "$tests/CheckHiddenNpc.ps1" 6>&1 | ForEach-Object { $output.Add([string]$_) } }
    catch {
        $failure = $_.Exception.Message
        if (!$Reject -or $failure -cne $Reject) { throw }
    }
    if ($Reject -and !$failure) { throw "Missing rejection for $Fault." }
    if (($steps -join ' ') -cne 'roots guard launch finally') { throw "Wrong hidden NPC steps for $Fault." }
    $pass = 'PASS hidden Hub NPC trial on a fresh pair.'
    if (@($output -ceq $pass).Count -ne [int](!$Reject)) { throw "Wrong success reporting for $Fault." }
    foreach ($key in $inherited.Keys) {
        if ([Environment]::GetEnvironmentVariable($key) -cne $inherited[$key]) {
            throw "Hidden NPC wrapper leaked $key after $Fault."
        }
    }
    [IO.File]::Open($dummy,'Open','ReadWrite','None').Dispose()
}

try {
    foreach ($key in $inherited.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key)
        [Environment]::SetEnvironmentVariable($key,$inherited[$key])
    }
    $fake = "$sandboxRoot/ModDev/Coop"
    $tests = [IO.Directory]::CreateDirectory("$fake/tests").FullName
    $scripts = [IO.Directory]::CreateDirectory("$fake/scripts").FullName
    $dummy = Join-Path ([IO.Directory]::CreateDirectory("$fake/build").FullName) 'RetubedCoop.dll'
    [IO.File]::WriteAllBytes($dummy,[byte[]](2,4,6))
    foreach ($role in 'Host','Guest') {
        [void][IO.Directory]::CreateDirectory("$fake/build/lab/Pair$role/profiles/$env:RETUBED_COOP_SESSION/coop")
    }
    Copy-Item -LiteralPath "$PSScriptRoot/CheckHiddenNpc.ps1" -Destination $tests
    Set-Content -LiteralPath "$tests/SoloGuard.ps1" -Value @'
function Get-SoloRoots([string]$InstallRoot) {
    if ($InstallRoot -ne $sandboxRoot) { throw 'Unexpected install root.' }
    $steps.Add('roots')
    'synthetic-save'
    'synthetic-vault'
}
function Invoke-SoloGuard([string[]]$Roots,[scriptblock]$Action) {
    if (($Roots -join ',') -cne 'synthetic-save,synthetic-vault') { throw 'Wrong guard locations.' }
    if ((Get-ChildItem Env:RETUBED_COOP_TRIAL_*) -or (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or
        (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) { throw 'Inherited trial reached the guard.' }
    $steps.Add('guard')
    try { & $Action } finally { $steps.Add('finally') }
    if ($Fault -eq 'guard') { throw 'Synthetic solo save change.' }
}
'@
    Set-Content -LiteralPath "$scripts/Start-Hub.ps1" -Value @'
[CmdletBinding()]
param([switch]$Pair,[switch]$Campaign,[guid]$Session)
$steps.Add('launch')
if (!$Pair -or !$Campaign -or $PSBoundParameters.Count -ne 3 -or !$Session -or
    $Session -eq [guid]::Empty -or !$seen.Add($Session)) { throw 'Wrong launch or reused session.' }
foreach ($role in 'Host','Guest') {
    if (Test-Path -LiteralPath "$fake/build/lab/Pair$role/profiles/$Session") { throw 'Existing profile selected.' }
}
if ($env:RETUBED_COOP_TRIAL_GIVE -cne 'hidden' -or $env:RETUBED_COOP_TRIAL_SEED -cne '-2000510018' -or
    @(Get-ChildItem Env:RETUBED_COOP_TRIAL_*).Count -ne 2 -or (Test-Path Env:RETUBED_COOP_TRADE_INTERRUPT) -or
    (Test-Path Env:RETUBED_COOP_PURCHASE_LAB)) { throw 'Invalid hidden NPC environment.' }
if ($env:OS -eq 'Windows_NT') {
    try { [IO.File]::Open($dummy,'Open','Write','ReadWrite').Dispose(); throw 'Plugin was writable.' }
    catch [IO.IOException] {}
}
if ($Fault -eq 'launch') { throw 'Synthetic hidden NPC failure.' }
'@
    Test-HiddenWrapper 'success'
    Test-HiddenWrapper 'launch' 'Synthetic hidden NPC failure.'
    foreach ($key in 'RETUBED_COOP_TRIAL_GIVE','RETUBED_COOP_TRIAL_SEED') {
        $inherited[$key] = $null
        [Environment]::SetEnvironmentVariable($key,[NullString]::Value)
    }
    Test-HiddenWrapper 'guard' 'Synthetic solo save change.'
    Test-HiddenWrapper 'clean'
    Write-Host 'PASS hidden NPC wrapper isolation, fresh pair, guard and failure cleanup.'
} finally {
    foreach ($key in $previous.Keys) {
        if ($null -eq $previous[$key]) { [Environment]::SetEnvironmentVariable($key,[NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($key,$previous[$key]) }
    }
    $target = Get-Item -LiteralPath $sandboxRoot
    if ($target.Parent.FullName -ne $parent.FullName -or $target.Name -ne $name -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid synthetic hidden NPC path.' }
    Remove-Item -LiteralPath $target.FullName -Recurse -Force
}
