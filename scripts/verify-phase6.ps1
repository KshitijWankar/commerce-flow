$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$stage='Preflight'
$runId=[Guid]::NewGuid().ToString('N')
$run=Join-Path $root ('artifacts/phase6/acceptance-'+$runId)
$names=@('DOTNET_CLI_HOME','NUGET_PACKAGES','ConnectionStrings__CommerceFlow','Jwt__SigningKey')
$previous=@{}
foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
$ef=@('--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')
function Invoke-Phase6DotNet([string[]]$Arguments){
    & dotnet @Arguments
    if($LASTEXITCODE -ne 0){throw "dotnet stage failed: $($Arguments[0]) (exit $LASTEXITCODE)"}
}
function Results([string]$Directory){
    $cases=@()
    foreach($file in Get-ChildItem -LiteralPath $Directory -Filter *.trx){
        [xml]$trx=Get-Content -LiteralPath $file.FullName
        $cases+=@($trx.TestRun.Results.UnitTestResult)
    }
    return $cases
}
Push-Location $root
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    $baseline=Get-Content artifacts/phase5/verification.json -Raw|ConvertFrom-Json
    if($baseline.Phase5Complete -ne $true -or $baseline.TestsPassed -lt 208 -or
        $baseline.TestsFailed -ne 0 -or $baseline.TestsNotExecuted -ne 0 -or
        $baseline.Build -ne 'Passed' -or $baseline.HostSmoke -ne 'Passed' -or
        $baseline.BrowserAcceptance -ne 'Passed' -or $baseline.PackageAudit -ne 'No known vulnerabilities reported'){
        throw 'Complete accepted Phase 5 evidence is required.'
    }
    $old=@(Results (Join-Path $root $baseline.TestReports))
    if($old.Count -ne $baseline.TestsPassed -or @($old|Where-Object outcome -ne Passed).Count -ne 0){
        throw 'Phase 5 baseline TRX evidence is incomplete.'
    }
    $oldBrowser=Get-Content (Join-Path $baseline.BrowserReports 'browser-verification.json') -Raw|ConvertFrom-Json
    if($oldBrowser.Passed -ne $true -or @($oldBrowser.Cases).Count -lt 2){throw 'Accepted browser baseline is incomplete.'}
    $env:DOTNET_CLI_HOME=Join-Path $root '.local'
    $env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $env:ConnectionStrings__CommerceFlow='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    if([string]::IsNullOrWhiteSpace($env:Jwt__SigningKey)){
        [byte[]]$random=New-Object byte[] 32
        $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
        try{$rng.GetBytes($random)}finally{$rng.Dispose()}
        $env:Jwt__SigningKey=[Convert]::ToBase64String($random)
    }
    $stage='Audited restore'
    Invoke-Phase6DotNet -Arguments @('restore','CommerceFlow.sln','--source','https://api.nuget.org/v3/index.json')
    $stage='NuGet audit'
    $audit=& dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1 --source https://api.nuget.org/v3/index.json
    if($LASTEXITCODE -ne 0){throw 'NuGet audit failed.'}
    $audit -join [Environment]::NewLine|Set-Content (Join-Path $run 'vulnerabilities.json') -Encoding UTF8
    $parsed=($audit -join [Environment]::NewLine)|ConvertFrom-Json
    if(@($parsed.projects).Count -ne 8 -or $parsed.logs -or $parsed.problems){throw 'NuGet audit is incomplete.'}
    foreach($project in $parsed.projects){foreach($framework in $project.frameworks){
        foreach($package in @($framework.topLevelPackages)+@($framework.transitivePackages)){
            if($package -and $package.vulnerabilities){throw 'Known vulnerable dependency found.'}
        }
    }}
    $stage='Build and model'
    Invoke-Phase6DotNet -Arguments @('tool','restore')
    Invoke-Phase6DotNet -Arguments @('build','CommerceFlow.sln','--no-restore')
    Invoke-Phase6DotNet -Arguments (@('ef','migrations','has-pending-model-changes','--no-build')+$ef)
    Invoke-Phase6DotNet -Arguments (@('ef','migrations','script','--idempotent','--output',(Join-Path $run 'migrations.sql'),'--no-build')+$ef)
    $stage='Database and seed'
    Invoke-Phase6DotNet -Arguments (@('ef','database','update','--no-build')+$ef)
    Invoke-Phase6DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true')
    $stage='Full .NET suite'
    $tests=Join-Path $run 'test-results'
    Invoke-Phase6DotNet -Arguments @('test','CommerceFlow.sln','--no-build','--no-restore','--logger','trx;LogFilePrefix=phase6','--results-directory',$tests)
    $results=@(Results $tests)
    if($results.Count -lt 254 -or @($results|Where-Object outcome -ne Passed).Count -ne 0){throw 'All .NET cases must pass, with no failures or skips.'}
    foreach($case in $old){
        if(@($results|Where-Object {$_.testName -ceq $case.testName -and $_.outcome -eq 'Passed'}).Count -ne 1){
            throw "Accepted case missing, duplicated or failing: $($case.testName)"
        }
    }
    $required=@{
        Phase6ReliabilitySqlTests=19
        Phase6ReplayHttpSqlTests=6
        Phase6FinancialRecoveryHttpTests=12
        Phase6ExpiryWorkerTests=2
        Phase6ProblemDetailsTests=4
        Phase6InvariantTests=3
    }
    foreach($entry in $required.GetEnumerator()){
        if(@($results|Where-Object {$_.testName -like ("*."+$entry.Key+".*") -and $_.outcome -eq 'Passed'}).Count -lt $entry.Value){
            throw "Required Phase 6 scenario evidence missing: $($entry.Key)"
        }
    }
    $stage='Host smokes'
    & ./scripts/verify-foundation.ps1
    if(-not $?){throw 'Host smokes failed.'}
    $stage='Real browser acceptance and npm audit'
    $browserStarted=[DateTimeOffset]::UtcNow
    & ./scripts/verify-browser.ps1 -Phase '6'
    if(-not $?){throw 'Browser acceptance failed.'}
    $browserSummary=Get-Content artifacts/phase6/browser-latest.json -Raw|ConvertFrom-Json
    if($browserSummary.Passed -ne $true -or [DateTimeOffset]::Parse($browserSummary.CompletedAtUtc) -lt $browserStarted){throw 'Fresh browser evidence required.'}
    $browser=Get-Content (Join-Path $browserSummary.ReportDirectory 'browser-verification.json') -Raw|ConvertFrom-Json
    if($browser.Passed -ne $true -or @($browser.Cases).Count -ne 4){throw 'All four browser cases must pass.'}
    foreach($case in $oldBrowser.Cases){if($case -cnotin $browser.Cases){throw "Browser baseline case missing: $case"}}
    foreach($case in @('phase6-last-unit-contention-and-original-command-recovery','phase6-stale-price-review-and-valid-financial-workflow')){
        if($case -cnotin $browser.Cases){throw "Required browser scenario missing: $case"}
    }
    $summary=@{
        Phase6Complete=$true;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');RunId=$runId
        Build='Passed';HostSmoke='Passed';PackageAudit='No known vulnerabilities reported'
        TestsPassed=$results.Count;TestsFailed=0;TestsNotExecuted=0;BaselineTestsPreserved=$old.Count
        TestReports=$tests;PackageAuditReport=(Join-Path $run 'vulnerabilities.json')
        BrowserAcceptance='Passed';BrowserTestsPassed=4;BrowserBaselinePreserved=@($oldBrowser.Cases).Count
        BrowserReports=$browserSummary.ReportDirectory;Migration='Existing migrations applied; no Phase 6 schema change'
    }
    $summary|ConvertTo-Json|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
    $summary|ConvertTo-Json|Set-Content artifacts/phase6/verification.json -Encoding UTF8
    Write-Output 'Phase 6 acceptance passed. Inspect verification.json, fresh TRX, browser reports and both audits.'
}catch{
    @{Phase6Complete=$false;FailedStage=$stage;RunId=$runId;RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');Reason=$_.Exception.Message}|
        ConvertTo-Json|Set-Content (Join-Path $run 'failed-attempt.json') -Encoding UTF8
    throw
}finally{
    foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])}
    Pop-Location
}
