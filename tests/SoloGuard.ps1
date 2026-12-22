# Dot-source before the launcher overrides RECOMPLAUNCHER_DATA. Resolving the
# documented locations does not open or create any player directories.
function Get-SoloRoots {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$InstallRoot)
    if ([string]::IsNullOrWhiteSpace($env:USERPROFILE)) { throw 'Missing Windows user profile root.' }
    $locations = @(
        [IO.Path]::Combine($env:USERPROFILE,'AppData','LocalLow','RETUBED','RETUBED')
        [IO.Path]::Combine($InstallRoot,'recompdata','userdata')
        if (![string]::IsNullOrWhiteSpace($env:RECOMPLAUNCHER_DATA)) {
            [IO.Path]::Combine($env:RECOMPLAUNCHER_DATA,'userdata')
        }
    )
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($location in $locations) {
        $full = [IO.Path]::GetFullPath($location)
        if ($seen.Add($full)) { $full }
    }
}

function Invoke-SoloGuard {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string[]]$Roots,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $ErrorActionPreference = 'Stop'

    # Directory.Exists also returns false on access errors. Only a genuinely
    # missing save tree is an acceptable empty baseline.
    function Test-SoloDirectory([string]$Path) {
        try { $flags = [IO.File]::GetAttributes($Path) }
        catch [IO.FileNotFoundException],[IO.DirectoryNotFoundException] { return $false }
        if (($flags -band [IO.FileAttributes]::ReparsePoint) -or !($flags -band [IO.FileAttributes]::Directory)) {
            throw 'Unsafe save directory.'
        }
        return $true
    }

    function Read-SoloManifest {
        $entries = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            foreach ($location in $soloLocations) {
                # Check ancestors from the drive down before traversing any child.
                $parents = [Collections.Generic.Stack[string]]::new()
                for ($dir = [IO.DirectoryInfo]::new($location); $null -ne $dir; $dir = $dir.Parent) {
                    $parents.Push($dir.FullName)
                }
                $present = $true
                foreach ($parent in $parents) {
                    if (!(Test-SoloDirectory $parent)) { $present = $false; break }
                }
                if (!$present) { continue }

                $pending = [Collections.Generic.Stack[string]]::new()
                foreach ($name in 'SaveData','Vault') {
                    $path = [IO.Path]::Combine($location,$name)
                    if (Test-SoloDirectory $path) { $pending.Push($path) }
                }
                while ($pending.Count) {
                    $path = $pending.Pop()
                    if (!(Test-SoloDirectory $path)) { throw 'Save directory disappeared.' }
                    $dir = [IO.DirectoryInfo]::new($path)
                    $entries.Add($path,"directory $($dir.LastWriteTimeUtc.Ticks)")
                    foreach ($child in $dir.GetFileSystemInfos()) {
                        if ($child.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unsafe save link.' }
                        if ($child.Attributes -band [IO.FileAttributes]::Directory) {
                            $pending.Push($child.FullName)
                            continue
                        }
                        $stream = $child.OpenRead()
                        try {
                            $digest = [Convert]::ToBase64String($sha.ComputeHash($stream))
                            $entries.Add($child.FullName,"file $($child.LastWriteTimeUtc.Ticks) $($stream.Length) $digest")
                        } finally { $stream.Dispose() }
                    }
                }
            }
        } catch {
            # Keep all filenames, digests and underlying IO errors private.
            throw 'Cannot safely inspect solo save state.'
        } finally { $sha.Dispose() }
        return ,$entries
    }

    # Pin relative paths before the action can change the working directory.
    $soloLocations = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    try {
        foreach ($soloRoot in $Roots) {
            if ([string]::IsNullOrWhiteSpace($soloRoot)) { throw 'Missing root.' }
            $absoluteRoot = [IO.Path]::GetFullPath($soloRoot)
            if ($absoluteRoot.Length -gt [IO.Path]::GetPathRoot($absoluteRoot).Length) {
                $absoluteRoot = $absoluteRoot.TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
            }
            [void]$soloLocations.Add($absoluteRoot)
        }
    } catch { throw 'Cannot safely inspect solo save state.' }
    $soloBefore = Read-SoloManifest
    $soloActionError = $null
    try { & $Action }
    catch { $soloActionError = $_ }
    try {
        $soloAfter = Read-SoloManifest
        if ($soloAfter.Count -ne $soloBefore.Count) { throw 'Solo save state changed.' }
        foreach ($entry in $soloBefore.GetEnumerator()) {
            if ($soloAfter[$entry.Key] -cne $entry.Value) { throw 'Solo save state changed.' }
        }
    } catch {
        if (!$soloActionError) { throw }
        Write-Warning 'Solo save isolation could not be confirmed after the action failed.' -WarningAction Continue
    }
    if ($soloActionError) { throw $soloActionError }
    Write-Host "PASS solo save isolation across $($soloLocations.Count) roots and $($soloBefore.Count) saved entries."
}
