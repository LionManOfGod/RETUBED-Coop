# The caller binds each log to one newly restored role before checking the trace.
function Assert-BlockedLog([string]$Role,[string[]]$Lines,[uint32]$Coin,[uint32]$Product) {
    $profiles = @($Lines -cmatch '^\[Recomp\] user data folder ')
    $events = @($Lines -cmatch '^\[(ATM|Store)\]|\[Store\] PASS purchase restart ')
    if (!$Coin -or !$Product -or $Role -cnotin 'Host','Guest' -or $profiles.Count -ne 1 -or
        $profiles[0] -cnotmatch '^\[Recomp\] user data folder \(-recomp-userdata\): (.+)$' -or
        $events.Count -lt 1 -or $events[0] -cnotmatch '^\[ATM\] Handoff slot=\(.+\) outlet=\(.+\)$' -or
        ($Lines -match '^\[(Error|Fatal)\s*:\s*Multiplayer by LionManOfGod\]|^\w[\w.]*Exception:|^\[Campaign\] Generated')) {
        throw "Invalid blocked ATM session for $Role."
    }
    $expected = @(
        $events[0]
        if ($Role -ceq 'Host') {
            "[ATM] Restored uncollected cash amount=50 product=$Product"
            "[ATM] Restored uncollected cash amount=50 product=$Product"
            $native = $profiles[0].Substring('[Recomp] user data folder (-recomp-userdata): '.Length)
            $lock = [IO.Path]::GetFullPath("$native/coop/slot-1/stores.bin.new")
            if ($events.Count -lt 4 -or !$events[3].StartsWith('[Store] Pickup delayed until the slot is writable. ') -or
                !$events[3].EndsWith($lock,[StringComparison]::OrdinalIgnoreCase)) {
                throw 'Missing locked ATM receipt claim in restored slot.'
            }
            $events[3]
            '[Store] PASS host pickup blocked while save locked.'
            '[ATM] Bundle ready for physical slot contact.'
            '[ATM] PASS first contact paid host, released second coin.'
            "[ATM] PASS blocked checkout coin id=$Coin content=$Product refused=2 host=50 guest=0"
        } else {
            '[ATM] Guest grabbed host payout.'
            "[ATM] PASS held blocked coin id=$Coin content=$Product hand=Right balance=0"
        }
        '[Info   :Multiplayer by LionManOfGod] [Store] PASS purchase restart read'
    )
    if (($events -join [char]10) -cne ($expected -join [char]10)) { throw "Wrong $Role blocked ATM trace." }
}

function Assert-BlockedPair([guid]$Id,[hashtable]$Previous,[datetime]$Began,[uint32]$Coin,[uint32]$Product) {
    foreach ($role in 'Host','Guest') {
        $profile = [IO.Path]::GetFullPath("$lab/Pair$role/profiles/$Id")
        $found = @(Get-ChildItem -LiteralPath "$lab/Pair$role/logs" -File -Filter 'player_*.log' |
            Where-Object { !$Previous.ContainsKey($_.FullName) })
        if ($found.Count -ne 1 -or $found[0].LastWriteTimeUtc -lt $Began) { throw "Expected one fresh $role ATM log." }
        $path = $found[0].FullName
        foreach ($entry in $path,"$path.summary.txt") {
            if (([IO.File]::GetAttributes($entry) -band [IO.FileAttributes]::ReparsePoint) -or
                [IO.File]::GetLastWriteTimeUtc($entry) -lt $Began) { throw 'Stale or linked ATM log.' }
        }
        $summary = @(Get-Content -LiteralPath "$path.summary.txt" -TotalCount 3)
        $lines = @(Get-Content -LiteralPath $path)
        if ($summary.Count -ne 3 -or $summary[0] -ne $path -or $summary[1] -cne 'exceptions: 0 (0 distinct)' -or
            $summary[2] -cne 'no crash' -or $lines -notcontains "[Recomp] user data folder (-recomp-userdata): $profile") {
            throw "Unclean or mismatched $role ATM session."
        }
        Assert-BlockedLog $role $lines $Coin $Product
    }
}
