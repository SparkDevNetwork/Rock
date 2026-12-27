<#
.SYNOPSIS
    Writes the results of C# test projects to the summary page of a GitHub
    Actions run.

.DESCRIPTION
    Shows "x passed, y failed" per project and target framework, with the failed
    tests and their messages below the table. It reads the TRX files that
    "dotnet test --report-trx" writes. Each framework writes its own file, named
    "<project>_<framework>_<arch>.trx".

    Used by ci.yml and integration-tests.yml.
#>
param(
    # The heading above the table.
    [Parameter( Mandatory )]
    [string] $Title,

    # The names of the test projects, in the order to list them.
    [Parameter( Mandatory )]
    [string[]] $Projects,

    # The folder with the TRX files.
    [string] $ResultsDirectory = "TestResults"
)

$rows = @()
$failures = @()

foreach ( $project in $Projects ) {
    $trxFiles = @( Get-ChildItem "$ResultsDirectory/$($project)_*.trx" -ErrorAction SilentlyContinue )
    if ( $trxFiles.Count -eq 0 ) {
        $rows += "| $project | | | | No results |"
        continue
    }

    foreach ( $trx in $trxFiles ) {
        $name = "$project ($( $trx.BaseName.Substring( $project.Length + 1 ).Split( '_' )[0] ))"
        $results = @( ( [xml]( Get-Content $trx -Raw ) ).TestRun.Results.UnitTestResult | Where-Object { $_ } )
        $failed = @( $results | Where-Object { $_.outcome -in "Failed", "Error", "Timeout", "Aborted" } )
        $passed = @( $results | Where-Object { $_.outcome -eq "Passed" } ).Count
        $skipped = $results.Count - $passed - $failed.Count
        $rows += "| $name | $passed | $($failed.Count) | $skipped | $($results.Count) |"

        foreach ( $result in $failed ) {
            $failures += "<details><summary>$name`: $($result.testName)</summary>`n`n``````text`n$($result.Output.ErrorInfo.Message)`n```````n</details>"
        }
    }
}

$summary = @( "### $Title", "", "| Project | Passed | Failed | Skipped | Total |", "|---|---:|---:|---:|---:|" ) + $rows
if ( $failures.Count -gt 0 ) {
    $summary += "", "#### Failed tests", ""
    $summary += $failures | Select-Object -First 50
}

$summary | Add-Content -Path $env:GITHUB_STEP_SUMMARY -Encoding utf8
