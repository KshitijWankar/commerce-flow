function Assert-P10AcceptedCases([object[]]$Cases, [string[]]$Baseline) {
    if($Baseline.Count -ne 411 -or $Cases.Count -ne 422){throw 'Expected all 411 accepted identities and eleven added cases.'}
    $identities=New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach($case in $Cases){
        if($null -eq $case -or $case.outcome -cne 'Passed' -or [string]::IsNullOrWhiteSpace($case.testName) -or -not $identities.Add([string]$case.testName)){
            throw 'Missing, duplicate, failed or skipped Phase 10 test evidence.'
        }
    }
    foreach($name in $Baseline){if(-not $identities.Contains($name)){throw 'An accepted Phase 9 identity is missing.'}}
}
