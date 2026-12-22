# Inspect only planner output. Never invoke a listed session.
$ErrorActionPreference = 'Stop'
$planner = Join-Path $PSScriptRoot 'PlanChecks.ps1'
$docs = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs'

function Assert-TaskPlan([hashtable]$Options,[string[]]$Ids,[string[]]$Sessions) {
    $rows = @(& $planner @Options 6>$null)
    $names = @($rows | ForEach-Object Session)
    if (!$names.Count -or $names[0] -cne 'Local checks' -or
        $names.Count -ne @($names | Sort-Object -Unique).Count -or 'Range checks' -in $names) {
        throw "Invalid active sessions $names"
    }
    if ($Sessions -and ($names -join '|') -cne ($Sessions -join '|')) {
        throw "Expected $Sessions in order. Got $names"
    }
    $assigned = @(foreach ($row in $rows) {
        if ('S1' -in $row.Covers.Split(' ') -or $row.Action -match 'both ranges|campaign and range cases|moving-target segment') {
            throw "Deferred work in active session $($row.Session)"
        }
        if ($row.TaskIds -isnot [string[]]) { throw "Missing task array for $($row.Session)" }
        foreach ($id in $row.TaskIds) {
            if ($id -like 'S1.*' -or !$id) { throw "Unexpected active task $id" }
            $id
        }
    })
    $expected = @($Ids | Sort-Object -Unique)
    if (($assigned | Sort-Object) -join '|' -cne ($expected -join '|')) {
        throw "Missing, duplicated or extra task assignments for $Ids"
    }
    $rows
}

function Assert-TaskRejected([hashtable]$Options) {
    try { $null = & $planner @Options 6>$null }
    catch { return }
    throw "Unexpectedly accepted selector $($Options.Keys)"
}

$local = 'Local checks'
$lan = 'LAN headsets'
$loss = 'Lost equipment'
foreach ($id in 'N1.01','N1.02') {
    $null = Assert-TaskPlan @{Task=$id} $id @($local,$lan)
}
$null = Assert-TaskPlan @{Task='N1.07'} 'N1.07' @($local,$loss)
$chain = 'N1.02','N1.07','N1.01','N1.07','N1.02'
$merged = @(Assert-TaskPlan @{Task=$chain} $chain @($local,$loss,$lan))
if ($merged[0].TaskIds.Count -or ($merged[1].TaskIds -join ',') -cne 'N1.07' -or
    ($merged[2].TaskIds | Sort-Object) -join ',' -cne 'N1.01,N1.02') {
    throw 'Lost equipment and shared headset tasks were attributed to the wrong sessions.'
}

$stock = 'E1.01','C1.02'
$null = Assert-TaskPlan @{Task='E1.01'} 'E1.01' @($local,'Vending stock')
$run = @(Assert-TaskPlan @{Task=$stock} $stock @($local,'Shuffled campaign'))
if ($run[0].TaskIds.Count -or $run[1].Action -notlike '*-FacilityShuffle -VendoReplacement -AutoGrid*') {
    throw 'Shuffled campaign did not retain the combined stock action and both task IDs.'
}

# All four readers consume one victory. An explicit new victory overrides a supplied archive.
$consumers = 'N1.09','N1.05','C5.03','C3.90'
$source = 'Campaign continuity'
$readers = 'Repeated hand recovery','Keycard shortcut','Repeat rewards','Shuffled recovery'
$ordered = @($local,$source) + $readers
$fresh = @(Assert-TaskPlan @{Task=$consumers} $consumers $ordered)
if ($fresh[1].TaskIds.Count) { throw 'Setup wrongly claimed a requested task.' }
$prior = [guid]::NewGuid()
$reused = @(Assert-TaskPlan @{Task=$consumers;CompletedProfile=$prior} $consumers (@($local) + $readers))
foreach ($row in $reused | Select-Object -Skip 1) {
    if (!$row.Action.Contains("-CompletedProfile $prior") -or $row.Action.Contains('-CompletedProfile <guid>')) {
        throw "Missing supplied victory for $($row.Session)"
    }
}
$explicit = $consumers + 'C1.06'
$new = @(Assert-TaskPlan @{Task=$explicit;CompletedProfile=$prior} $explicit $ordered)
if (($new[1].TaskIds -join ',') -cne 'C1.06' -or ($new.Action -match "$prior")) {
    throw 'A prior victory replaced requested campaign continuity.'
}

$checklist = @(Get-Content -LiteralPath "$docs/Work-checklist.md")
$open = @(foreach ($line in $checklist) {
    if ($line -cmatch '^\| \[ \] \| ([A-Za-z0-9]+\.\d+) \|') { $Matches[1] }
})
if (@(& $planner -OpenTasks -Work S1 6>$null).Count) { throw 'Deferred scope scheduled an active session.' }
if ($open.Count) { $null = Assert-TaskPlan @{OpenTasks=$true} $open }
$scopes = @(
    @{Args=@{Work='N1'}; Codes='N1'}
    @{Args=@{Group='Recovery'}; Codes='G1|N1'}
    @{Args=@{Tier='P2'}; Codes='VR|Campaign|Load|Distribution'}
    @{Args=@{Tier='P1';Group='Recovery';Work='N1','C4'}; Codes='N2|N3|N4|V1|E1|A1|G1|N1|C4'}
)
foreach ($scope in $scopes) {
    $options = $scope.Args
    $options.OpenTasks = $true
    $ids = @($open -cmatch "^($($scope.Codes))\.")
    if ($ids.Count) { $null = Assert-TaskPlan $options $ids }
}

foreach ($bad in @(@{Task='N1.01','N1.999'},@{Task='S1.01'},@{Task='N1.01';OpenTasks=$true},
    @{Task='N1.01';Work='N1'},@{Task='N1.01';Tier='P0'},@{Task='N1.01';Group='Recovery'},
    @{Task='N1.01';Related=$true},@{OpenTasks=$true;Related=$true})) {
    Assert-TaskRejected $bad
}

# Test checked-off rows without requiring any change to the real work list.
# Copy only the planner and its documents. Referenced launchers are empty placeholders.
$parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$name = 'task-selection-' + [guid]::NewGuid().ToString('N')
$temp = New-Item -ItemType Directory -Path (Join-Path $parent $name)
try {
    $fixture = $temp.FullName
    foreach ($folder in 'docs','scripts','tests') {
        $null = [IO.Directory]::CreateDirectory("$fixture/$folder")
    }
    foreach ($file in 'Test-plan.md','Remaining-work.md','Test-history.md') {
        Copy-Item -LiteralPath "$docs/$file" -Destination "$fixture/docs"
    }
    foreach ($cmd in [regex]::Matches((Get-Content -Raw -LiteralPath "$docs/Test-plan.md"),'\./(?:scripts|tests)/[A-Za-z0-9-]+\.ps1')) {
        [IO.File]::WriteAllText((Join-Path $fixture $cmd.Value),'')
    }
    Copy-Item -LiteralPath $planner -Destination "$fixture/tests/PlanChecks.ps1" -Force
    $planner = "$fixture/tests/PlanChecks.ps1"
    # Match real headings, punctuation and task boundaries in a shared result.
    @('','## Fixture 42, shared recovery','','Verified N1.01 and N1.03.',
      '','## Fixture 42 control','','N1.010, XN1.01 and n1.01 do not name the active task.') |
        Add-Content -LiteralPath "$fixture/docs/Test-history.md" -Encoding utf8
    $sample = @(foreach ($line in $checklist) {
        if ($line -cmatch '^\| \[[ xX]\] \| (N1\.01|N1\.03) \|') {
            "| [x] | $($Matches[1]) | Synthetic check | LAN headsets | [synthetic](Test-history.md#fixture-42-shared-recovery) |"
        } elseif ($line -cmatch '^\| \[[ xX]\] \| N1\.02 \|') {
            $line -replace '^\| \[[ xX]\]', '| [ ]'
        } else { $line }
    })
    $sample | Set-Content -LiteralPath "$fixture/docs/Work-checklist.md" -Encoding utf8
    $null = Assert-TaskPlan @{Task='N1.01','N1.03'} @('N1.01','N1.03') @($local,$lan)
    $remain = @($open | Where-Object { $_ -like 'N1.*' -and $_ -notin 'N1.01','N1.03' }) + 'N1.02'
    $null = Assert-TaskPlan @{OpenTasks=$true;Work='N1'} $remain
    foreach ($bad in 'Missing evidence','](Test-history.md#fixture-42-shared-recovery)',
        '[dead](Test-history.md#fixture-42-missing)','[wrong](Test-history.md#fixture-42-control)',
        '[wrong case](test-history.md#fixture-42-shared-recovery)') {
        $sample -replace '^(\| \[x\] \| N1\.01 \| [^|]+ \| [^|]+ \|).*',('$1 '+$bad+' |') |
            Set-Content -LiteralPath "$fixture/docs/Work-checklist.md" -Encoding utf8
        Assert-TaskRejected @{OpenTasks=$true}
    }
    # Conventional selectors read the full matrix independently of the active task list.
    $normal = @(& $planner -Work N1 6>$null)
    if ('Ownership restart' -notin $normal.Session -or $normal[0].PSObject.Properties['TaskIds']) {
        throw 'Task checks changed the conventional planner mode.'
    }
} finally {
    $target = Get-Item -LiteralPath $temp.FullName -Force
    if ($target.Name -cne $name -or $target.FullName -ne (Join-Path $parent $name) -or
        ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected task fixture path.' }
    Remove-Item -LiteralPath $target.FullName -Force -Recurse
}
Write-Host 'PASS exact and open tasks, shared sessions, campaign dependencies and checked-off evidence.'
