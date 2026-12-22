# Run the launcher's failure branches in memory. No jobs, profiles or executables.
$ErrorActionPreference = 'Stop'
$file = (Resolve-Path -LiteralPath "$PSScriptRoot/../scripts/Start-Hub.ps1").Path
$errors = $null
$tree = [Management.Automation.Language.Parser]::ParseFile($file,[ref]$null,[ref]$errors)
if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
$jobs = @($tree.FindAll({
    param($n)
    $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Start-Job'
},$true))
if ($jobs.Count -ne 1) { throw 'Expected one pair job.' }
$parameters = $jobs[0].CommandElements[2].ScriptBlock.ParamBlock.Parameters.Name.VariablePath.UserPath
$arguments = $jobs[0].CommandElements[-1].Elements.Extent.Text
if ($parameters.Count -ne $arguments.Count -or
    ($parameters[-3..-1] -join ',') -cne 'failureMarker,shopTrial,shopHostMarker' -or
    ($arguments[-3..-1] -join ',') -cne '$failureMarker,$shopTrial,$shopHostMarker') {
    throw 'Pair job signal arguments do not match.'
}
$branches = $tree.FindAll({param($n) $n -is [Management.Automation.Language.IfStatementAst]},$true)
function Get-BranchText([string]$Pattern,[switch]$WithElse) {
    $nodes = @($branches | Where-Object { ($null -ne $_.ElseClause) -eq $WithElse.IsPresent -and $_.Clauses[0].Item1.Extent.Text -match $Pattern })
    if ($nodes.Count -ne 1) { throw "Expected a single launcher branch for $Pattern" }
    $nodes[0].Extent.Text
}
function New-IsolatedBlock([string]$Code) {
    $code = $Code.Replace('$env:RETUBED_COOP_TRIAL_','$mock_').Replace('& $python','Write-TestExit')
    $code = $code.Replace('Set-Content','Write-TestSignal').Replace('Test-Path','Test-SignalPath')
    $block = [scriptblock]::Create($code)
    foreach ($call in $block.Ast.FindAll({param($n) $n -is [Management.Automation.Language.CommandAst]},$true)) {
        if ($call.GetCommandName() -notin 'Join-Path','ForEach-Object','Write-TestExit','Write-TestSignal','Test-SignalPath') {
            throw "Unexpected launcher command $($call.Extent.Text)"
        }
    }
    $block
}
$init = @($tree.EndBlock.Statements | Where-Object {
    $_ -is [Management.Automation.Language.AssignmentStatementAst] -and
    $_.Left.Extent.Text -in '$failureMarker','$shopHostMarker','$shopTrial'
})
if ($init.Count -ne 3) { throw 'Missing shop trial initialization.' }
$selectMode = New-IsolatedBlock (($init.Extent.Text -join [Environment]::NewLine) + [Environment]::NewLine +
    (Get-BranchText '^\$Smoke .*?\$shopTrial -or'))
# Extract only the shop and ordinary fallback arms. The observer arm starts real clients.
$nativeIf = @($branches | Where-Object {
    $_.ElseClause -and $_.Clauses.Count -eq 2 -and
    $_.Clauses[0].Item1.Extent.Text -ceq '$ThirdObserver -and !$HostAddress' -and
    $_.Clauses[1].Item1.Extent.Text -ceq '$shopTrial'
})
if ($nativeIf.Count -ne 1) { throw 'Expected one shop launch branch after the observer.' }
$native = New-IsolatedBlock ('if ($shopTrial) ' + $nativeIf[0].Clauses[1].Item2.Extent.Text +
    ' else ' + $nativeIf[0].ElseClause.Extent.Text)
$onError = New-IsolatedBlock (Get-BranchText '^\$failureMarker -and')
$beforeGuest = New-IsolatedBlock ((Get-BranchText '^\$shopHostMarker -and \(Test-Path') + [Environment]::NewLine + '$true')

$Session = [guid]::NewGuid()
$id = "$Session"
$project = Join-Path ([IO.Path]::GetTempPath()) "Synthetic shop $id"
$profile = Join-Path $project "build/lab/PairHost/profiles/$id"
$Pair = $Campaign = $Smoke = $true
$menu = $ResumeCampaign = $false
$CampaignSlot = 1
$HostAddress = $null
$mock_GIVE = 'hidden'
$mock_HUB_SHOPS = $id
$mock_REJOIN = $mock_TRADE = $mock_TRADE_PARK = ''
$variables = @{}
foreach ($mode in 'host','guest','slot','empty','unknown','') {
    $mock_SHOP_RESCUED = $mode
    . $selectMode
    $wanted = $mode -in 'host','guest','slot','empty'
    if ([bool]$shopHostMarker -ne $wanted -or [bool]$failureMarker -ne $wanted) { throw "Unexpected signals for $mode" }
}
$mock_SHOP_RESCUED = 'guest'
$mock_HUB_SHOPS = [guid]::NewGuid().ToString()
. $selectMode
if ($failureMarker -or $shopHostMarker) { throw 'Accepted stale shop GUID.' }
$mock_HUB_SHOPS = $id
. $selectMode
$stale = $shopHostMarker
. $selectMode
$key = $variables.RETUBED_COOP_TRIAL_GUEST_NONCE
if ($key -cnotmatch '^[0-9a-f]{32}$' -or $stale -ceq $shopHostMarker -or
    $shopHostMarker -cne (Join-Path $project "build/lab/PairGuest/profiles/$id/host-failed.$key") -or
    $failureMarker -cne (Join-Path $profile "guest-failed.$key")) { throw 'Wrong profile or nonce.' }

function Test-SignalPath($LiteralPath,$PathType) { $LiteralPath -ceq $present -and $PathType -ceq 'Leaf' }
$present = $stale
if (!(& $beforeGuest)) { throw 'Stale marker cancelled launch.' }
$present = $shopHostMarker
if (& $beforeGuest) { throw 'Ignored confirmed host failure before guest launch.' }

$signals = [Collections.Generic.List[string]]::new()
function Write-TestSignal($LiteralPath,$Value) {
    if ($Value -cne 'failed') { throw 'Unexpected failure marker.' }
    $signals.Add($LiteralPath)
}
function Write-TestExit {
    Set-Variable -Scope 1 -Name LASTEXITCODE -Value $code
    if ($reported -ne 'missing') { "game exited, code $reported" }
}
$flags = @()
$game = 'unused'
function Test-ShopReturn([int]$code,[string]$reported,[bool]$expected) {
    foreach ($HostAddress in $null,'127.0.0.1') {
        $signals.Clear()
        if ($HostAddress) {
            try { $null = & { . $native; throw 'Failed subsequent log assertion' } }
            catch { . $onError }
            $target = $failureMarker
        } else {
            $null = . $native
            if ($gameExitCode -ne $code) { throw 'Masked host status.' }
            $target = $shopHostMarker
        }
        if ($signals.Count -ne [int]$expected -or ($expected -and $signals[0] -cne $target)) {
            throw "Wrong signal for peer '$HostAddress' status $code report $reported"
        }
    }
}
Test-ShopReturn 1 1 $true
Test-ShopReturn -1073741819 3221225477 $true
Test-ShopReturn 0 0 $false
Test-ShopReturn 0 1 $false
Test-ShopReturn 1 0 $false
Test-ShopReturn 1 missing $false
Test-ShopReturn 1 2 $false

# A cold pickup is a new shop pair. Never write to the completed sale or
# confuse its purchase receipt folder with the two peer failure signals.
$Session = [guid]::NewGuid()
$id = "$Session"
$profile = Join-Path $project "build/lab/PairHost/profiles/$id"
$mock_SHOP_RESCUED = 'slot'
$mock_HOST_STOCK = '1'
$mock_STORE = '0'
$mock_PURCHASE = 'read'
$mock_SHOP_COLD = $id
. $selectMode
if ($failureMarker -or $shopHostMarker) { throw 'Accepted old sale as replay session.' }
$mock_HUB_SHOPS = $id
. $selectMode
$replayKey = $variables.RETUBED_COOP_TRIAL_GUEST_NONCE
if (!$shopTrial -or $replayKey -ceq $key -or
    $shopHostMarker -cne (Join-Path $project "build/lab/PairGuest/profiles/$id/host-failed.$replayKey") -or
    $failureMarker -cne (Join-Path $profile "guest-failed.$replayKey")) { throw 'Wrong cold shop signal scope.' }
Test-ShopReturn 1 1 $true
Test-ShopReturn 0 0 $false
Test-ShopReturn 1 missing $false
$mock_SHOP_COLD = $mock_PURCHASE = $mock_STORE = $mock_HOST_STOCK = ''

$id = [guid]::NewGuid().ToString()
try {
    $HostAddress = '127.0.0.1'
    $code = $reported = 1
    $null = & { . $native }
    throw 'Expected a guest error.'
} catch {
    if ($_.Exception.Data['ShopGuestExit'] -cne "$Session") { throw }
    . $onError
}
if ($signals.Count) { throw 'Wrong guest session triggered a signal.' }
$HostAddress = $null
$mock_REJOIN = 'write'
$mock_TRADE_PARK = $mock_TRADE = '1'
. $selectMode
if ($shopTrial -or $shopHostMarker -or !$failureMarker) { throw 'Unexpected TradePark mode.' }
$signals.Clear()
try { throw 'TradePark failure' } catch { . $onError }
if ($signals.Count -ne 1 -or $signals[0] -cne $failureMarker) { throw 'Lost TradePark signal.' }
Write-Host 'PASS isolated shop pair failure signals and TradePark compatibility.'
