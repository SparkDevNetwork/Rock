<#
.SYNOPSIS
    Finds folders and files whose casing on disk doesn't match the casing git
    tracks, and optionally renames them to match.

.DESCRIPTION
    When a commit renames a folder or file by case only (for example
    "WorkFlow" to "Workflow"), a pull on Windows or macOS doesn't always
    change the name on disk. Git deletes the old files and writes the new
    ones, but a folder that still holds untracked or ignored files (or that
    something like Visual Studio has open) is never removed, so it keeps its
    old casing. Git status stays clean because the file system ignores case.

    The stale casing matters because tools read names from disk. Visual
    Studio, for example, builds the default namespace of a new class from
    the folder name, so new files would get the old namespace.

    Without -Fix, the script only reports mismatches. With -Fix, it renames
    each one through a temporary name, parent folders first. The contents of
    a renamed folder, including untracked and ignored files, are kept.

    Only paths git tracks are checked. Ignored build output (for example
    RockWeb/Obsidian/Blocks) isn't in git, so its casing is never checked.
    Deleting such a folder and rebuilding gives it the new casing.

.PARAMETER Fix
    Rename the mismatched folders and files to the casing git tracks.

.EXAMPLE
    .\fix-path-casing.ps1
    Lists every mismatch. Exits with code 1 if any are found.

.EXAMPLE
    .\fix-path-casing.ps1 -Fix
    Renames every mismatch. Close Visual Studio first.
#>
[CmdletBinding()]
param(
    [switch] $Fix
)

$ErrorActionPreference = "Stop"

# Suffix of the temporary name used for the two-step rename.
$tempSuffix = ".casefix-tmp"

# Read git's output as UTF-8 so non-ASCII names compare correctly.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$repoRoot = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
if ( $LASTEXITCODE -ne 0 ) {
    Write-Error "Could not find the git repository root."
}

$trackedFiles = git -C $repoRoot -c core.quotepath=off ls-files
if ( $LASTEXITCODE -ne 0 ) {
    Write-Error "git ls-files failed."
}

# Map each parent folder (lower case) to the names git expects in it, keyed
# by lower-case name so a lookup finds the entry whatever its disk casing.
$expectedNamesByParent = @{}

# The git casing of each parent folder, used to show readable paths.
$parentPathsByKey = @{}

function Add-ExpectedName( [string] $parent, [string] $name ) {
    $parentKey = $parent.ToLowerInvariant()
    $names = $expectedNamesByParent[$parentKey]
    if ( $null -eq $names ) {
        $names = @{}
        $expectedNamesByParent[$parentKey] = $names
        $parentPathsByKey[$parentKey] = $parent
    }

    $names[$name.ToLowerInvariant()] = $name
}

foreach ( $file in $trackedFiles ) {
    $segments = $file.Split( "/" )
    $parent = ""

    foreach ( $segment in $segments ) {
        Add-ExpectedName $parent $segment

        if ( $parent -eq "" ) {
            $parent = $segment
        }
        else {
            $parent = "$parent/$segment"
        }
    }
}

# Compare each folder's entries on disk with the expected names. Listing
# each folder once keeps this fast on a large repository.
$mismatches = New-Object System.Collections.Generic.List[object]

foreach ( $parentKey in $expectedNamesByParent.Keys ) {
    $parentPath = Join-Path $repoRoot $parentKey
    if ( -not [System.IO.Directory]::Exists( $parentPath ) ) {
        continue
    }

    $names = $expectedNamesByParent[$parentKey]
    $entries = ( New-Object System.IO.DirectoryInfo $parentPath ).EnumerateFileSystemInfos()

    foreach ( $entry in $entries ) {
        # An entry still holding the temporary name from an interrupted
        # -Fix run is a mismatch too, so a rerun finishes the rename.
        $lookupName = $entry.Name
        if ( $lookupName.EndsWith( $tempSuffix, [System.StringComparison]::OrdinalIgnoreCase ) ) {
            $lookupName = $lookupName.Substring( 0, $lookupName.Length - $tempSuffix.Length )
        }

        $expectedName = $names[$lookupName.ToLowerInvariant()]
        $isMismatch = $null -ne $expectedName -and $expectedName -cne $entry.Name

        if ( $isMismatch ) {
            # Parent in git's casing plus the name as it is on disk.
            $parentPath = $parentPathsByKey[$parentKey]
            if ( $parentPath -eq "" ) {
                $relativePath = $entry.Name
            }
            else {
                $relativePath = "$parentPath/$( $entry.Name )"
            }

            $mismatches.Add( [pscustomobject]@{
                    Path         = $relativePath
                    ExpectedName = $expectedName
                    Depth        = $relativePath.Split( "/" ).Length
                } )
        }
    }
}

if ( $mismatches.Count -eq 0 ) {
    Write-Host "All tracked folder and file names match the casing in git." -ForegroundColor Green
    exit 0
}

# Parents first, so a child's path is still valid after its parent is
# renamed (the file system ignores case, so the old path keeps working).
$sortedMismatches = $mismatches | Sort-Object Depth, Path

foreach ( $mismatch in $sortedMismatches ) {
    Write-Host "$( $mismatch.Path ) -> $( $mismatch.ExpectedName )"
}

if ( -not $Fix ) {
    Write-Host ""
    Write-Host "$( $mismatches.Count ) name(s) don't match the casing in git. Run again with -Fix to rename them." -ForegroundColor Yellow
    exit 1
}

# Renames a folder or file, retrying for a few seconds. Right after a large
# folder is renamed, antivirus or the search indexer can briefly lock it.
function Rename-WithRetry( [string] $path, [string] $newName ) {
    $attempt = 0
    while ( $true ) {
        try {
            Rename-Item -LiteralPath $path -NewName $newName
            return
        }
        catch {
            $attempt++
            if ( $attempt -ge 10 ) {
                throw
            }

            Start-Sleep -Milliseconds 500
        }
    }
}

$failedCount = 0

foreach ( $mismatch in $sortedMismatches ) {
    $fullPath = Join-Path $repoRoot $mismatch.Path
    $parentPath = Split-Path $fullPath -Parent
    $originalName = Split-Path $fullPath -Leaf
    $tempName = "$( $mismatch.ExpectedName )$tempSuffix"
    $tempPath = Join-Path $parentPath $tempName
    $isAlreadyTemp = $originalName.EndsWith( $tempSuffix, [System.StringComparison]::OrdinalIgnoreCase )

    # A case-only rename isn't reliable on a case-insensitive file system,
    # so go through a temporary name. An entry left with the temporary name
    # by an interrupted run only needs the second step.
    try {
        if ( -not $isAlreadyTemp ) {
            Rename-WithRetry $fullPath $tempName
        }
    }
    catch {
        $failedCount++
        Write-Warning "Could not rename $( $mismatch.Path ): $( $_.Exception.Message )"
        continue
    }

    try {
        Rename-WithRetry $tempPath $mismatch.ExpectedName
    }
    catch {
        $failedCount++
        $message = $_.Exception.Message

        # Put the original name back, so the folder isn't left missing.
        try {
            Rename-WithRetry $tempPath $originalName
            Write-Warning "Could not rename $( $mismatch.Path ), so its name was left unchanged: $message"
        }
        catch {
            Write-Warning "Could not rename $( $mismatch.Path ). It is still named $tempName; run this script again to finish: $message"
        }
    }
}

Write-Host ""
if ( $failedCount -gt 0 ) {
    Write-Host "$failedCount rename(s) failed. Close anything using those folders (such as Visual Studio) and run again." -ForegroundColor Red
    exit 1
}

Write-Host "Renamed $( $mismatches.Count ) name(s) to match the casing in git." -ForegroundColor Green
exit 0
