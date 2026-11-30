$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$stage='Preflight'
$runId=[Guid]::NewGuid().ToString('N')
$run=Join-Path $root ('artifacts/phase7/acceptance-'+$runId)
$names=@('DOTNET_CLI_HOME','NUGET_PACKAGES','ConnectionStrings__CommerceFlow','ConnectionStrings__Notifications','Jwt__SigningKey','Notifications__SigningKey','Notifications__DeliveryProfile','Notifications__BaseUrl')
$previous=@{}
foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
$commerceEf=@('--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')
$notificationEf=@('--project','src/CommerceFlow.Notifications.Infrastructure','--startup-project','src/CommerceFlow.Notifications.Worker','--context','NotificationDbContext')
function Invoke-Phase7DotNet([string[]]$Arguments){
    & dotnet @Arguments
    if($LASTEXITCODE -ne 0){throw "dotnet stage failed: $($Arguments[0]) (exit $LASTEXITCODE)"}
}
function Read-Cases([string]$Directory){
    $cases=@()
    foreach($file in Get-ChildItem -LiteralPath $Directory -Filter *.trx){
        [xml]$trx=Get-Content -LiteralPath $file.FullName
        $cases+=@($trx.TestRun.Results.UnitTestResult)
    }
    return $cases
}
function New-VerificationKey {
    [byte[]]$bytes=New-Object byte[] 32
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
    return [Convert]::ToBase64String($bytes)
}
Push-Location $root
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    $baseline=Get-Content artifacts/phase6/verification.json -Raw|ConvertFrom-Json
    if($baseline.Phase6Complete -ne $true -or $baseline.TestsPassed -lt 254 -or
        $baseline.TestsFailed -ne 0 -or $baseline.TestsNotExecuted -ne 0 -or
        $baseline.Build -ne 'Passed' -or $baseline.HostSmoke -ne 'Passed' -or
        $baseline.BrowserAcceptance -ne 'Passed' -or $baseline.PackageAudit -ne 'No known vulnerabilities reported'){
        throw 'Complete accepted Phase 6 baseline evidence required.'
    }
    $old=@(Read-Cases $baseline.TestReports)
    if($old.Count -ne $baseline.TestsPassed -or @($old|Where-Object outcome -ne Passed).Count -ne 0){throw 'Phase 6 TRX baseline incomplete.'}
    $oldBrowser=Get-Content (Join-Path $baseline.BrowserReports 'browser-verification.json') -Raw|ConvertFrom-Json
    if($oldBrowser.Passed -ne $true -or @($oldBrowser.Cases).Count -ne 4){throw 'Four-case browser baseline required.'}
    $env:DOTNET_CLI_HOME=Join-Path $root '.local'
    $env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $env:ConnectionStrings__CommerceFlow='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    $env:ConnectionStrings__Notifications='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    $env:Notifications__DeliveryProfile='Local'
    $env:Jwt__SigningKey=New-VerificationKey
    $env:Notifications__SigningKey=New-VerificationKey
    $stage='Audited restore'
    Invoke-Phase7DotNet -Arguments @('restore','CommerceFlow.sln','--source','https://api.nuget.org/v3/index.json')
    $stage='Expanded solution NuGet audit'
    $audit=& dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1 --source https://api.nuget.org/v3/index.json
    if($LASTEXITCODE -ne 0){throw 'NuGet vulnerability scan failed.'}
    $audit -join [Environment]::NewLine|Set-Content (Join-Path $run 'vulnerabilities.json') -Encoding UTF8
    $parsed=($audit -join [Environment]::NewLine)|ConvertFrom-Json
    $projectCount=[regex]::Matches([IO.File]::ReadAllText((Join-Path $root 'CommerceFlow.sln')),'(?m)^Project\([^\r\n]+\.csproj"').Count
    if($projectCount -lt 12 -or @($parsed.projects).Count -ne $projectCount -or $parsed.logs -or $parsed.problems){throw 'Expanded audit does not cover every solution project.'}
    foreach($project in $parsed.projects){foreach($framework in $project.frameworks){
        foreach($package in @($framework.topLevelPackages)+@($framework.transitivePackages)){
            if($package -and $package.vulnerabilities){throw 'Known vulnerable dependency found.'}
        }
    }}
    $stage='Build, model and independent publication'
    Invoke-Phase7DotNet -Arguments @('tool','restore')
    Invoke-Phase7DotNet -Arguments @('build','CommerceFlow.sln','--no-restore')
    foreach($ef in @($commerceEf,$notificationEf)){
        Invoke-Phase7DotNet -Arguments (@('ef','migrations','has-pending-model-changes','--no-build')+$ef)
    }
    Invoke-Phase7DotNet -Arguments (@('ef','migrations','script','--idempotent','--output',(Join-Path $run 'commerce-migrations.sql'),'--no-build')+$commerceEf)
    Invoke-Phase7DotNet -Arguments (@('ef','migrations','script','--idempotent','--output',(Join-Path $run 'notification-migrations.sql'),'--no-build')+$notificationEf)
    $publish=Join-Path $run 'notifications-publish'
    Invoke-Phase7DotNet -Arguments @('publish','src/CommerceFlow.Notifications.Worker','--configuration','Debug','--no-build','--no-restore','--output',$publish)
    if(-not(Test-Path (Join-Path $publish 'CommerceFlow.Notifications.Worker.dll'))){throw 'Independent publication missing.'}
    foreach($forbidden in @('CommerceFlow.API.dll','CommerceFlow.Infrastructure.dll','CommerceFlow.Application.dll','CommerceFlow.Domain.dll','CommerceFlow.Web.dll')){
        if(Test-Path (Join-Path $publish $forbidden)){throw "Publication contains a forbidden commerce implementation dependency: $forbidden"}
    }
    $stage='Owned migrations and compatibility seed'
    Invoke-Phase7DotNet -Arguments (@('ef','database','update','--no-build')+$commerceEf)
    Invoke-Phase7DotNet -Arguments (@('ef','database','update','--no-build')+$notificationEf)
    Invoke-Phase7DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true')
    $stage='Full .NET regression and extracted-service scenarios'
    $tests=Join-Path $run 'test-results'
    Invoke-Phase7DotNet -Arguments @('test','CommerceFlow.sln','--no-build','--no-restore','--logger','trx;LogFilePrefix=phase7','--results-directory',$tests)
    $results=@(Read-Cases $tests)
    if($results.Count -lt 295 -or @($results|Where-Object outcome -ne Passed).Count -ne 0){throw 'All cases must pass; no failures/skips permitted.'}
    foreach($case in $old){
        if(@($results|Where-Object {$_.testName -ceq $case.testName -and $_.outcome -eq 'Passed'}).Count -ne 1){throw "Baseline case missing, duplicated or failing: $($case.testName)"}
    }
    $budgetCase='CommerceFlow.IntegrationTests.BrowserAccountFormsHttpTests.Recovery_rate_limit_stops_forwarding_and_a_new_web_fixture_has_an_independent_budget'
    if(@($results|Where-Object {$_.testName -ceq $budgetCase -and $_.outcome -eq 'Passed'}).Count -ne 1){throw 'Required browser account-budget regression evidence missing.'}
    $required=@{NotificationJobTests=7;PrivateMailSinkTests=2;NotificationSecurityHttpTests=8;RemoteDeliveryHttpTests=4;NotificationArchitectureTests=5;RemoteProfileConfigurationTests=4;NotificationPersistenceSqlTests=8;NotificationContractSqlTests=1;RemoteRecoverySqlTests=1}
    foreach($entry in $required.GetEnumerator()){
        if(@($results|Where-Object {$_.testName -like ("*."+$entry.Key+".*") -and $_.outcome -eq 'Passed'}).Count -lt $entry.Value){throw "Required Phase 7 scenario evidence missing: $($entry.Key)"}
    }
    $stage='Commerce host smokes'
    & ./scripts/verify-foundation.ps1
    if(-not $?){throw 'Host smoke failed.'}
    $stage='Browser regression, remote profile and npm audit'
    $browserStarted=[DateTimeOffset]::UtcNow
    & ./scripts/verify-browser.ps1 -Phase '7'
    if(-not $?){throw 'Browser acceptance failed.'}
    $browserSummary=Get-Content artifacts/phase7/browser-latest.json -Raw|ConvertFrom-Json
    if($browserSummary.Passed -ne $true -or [DateTimeOffset]::Parse($browserSummary.CompletedAtUtc) -lt $browserStarted){throw 'Fresh browser results required.'}
    $browser=Get-Content (Join-Path $browserSummary.ReportDirectory 'browser-verification.json') -Raw|ConvertFrom-Json
    if($browser.Passed -ne $true -or @($browser.Cases).Count -ne 4){throw 'Four baseline commerce journeys required.'}
    foreach($case in $oldBrowser.Cases){if($case -cnotin $browser.Cases){throw "Browser case missing: $case"}}
    $focused=Get-Content (Join-Path $browserSummary.ReportDirectory 'variant-tests.tap') -Raw
    if($focused -notmatch '(?m)^# pass 2\s*$' -or $focused -notmatch '(?m)^# fail 0\s*$' -or $focused -notmatch '(?m)^# skipped 0\s*$' -or $focused -notmatch '(?m)^# cancelled 0\s*$'){throw 'Both focused browser cases must pass.'}
    foreach($name in @('Variant GUID selects the enabled option while asserting its name and price','Missing variant, changed price and disabled stock fail instead of selecting a fallback')){
        if(-not $focused.Contains($name)){throw 'Focused browser identity missing.'}
    }
    $remote=Get-Content (Join-Path $browserSummary.ReportDirectory 'remote-browser-verification.json') -Raw|ConvertFrom-Json
    if($remote.Passed -ne $true -or @($remote.Cases).Count -ne 1 -or $remote.Cases[0] -cne 'remote-delivery-password-recovery'){throw 'Remote browser recovery evidence missing.'}
    $summary=@{
        Phase7Complete=$true;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');RunId=$runId
        Build='Passed';IndependentNotificationPublish='Passed';HostSmoke='Passed';PackageAudit='No known vulnerabilities reported';AuditedProjects=$projectCount
        TestsPassed=$results.Count;TestsFailed=0;TestsNotExecuted=0;BaselineTestsPreserved=$old.Count
        TestReports=$tests;PackageAuditReport=(Join-Path $run 'vulnerabilities.json')
        BrowserAcceptance='Passed';BrowserFocusedPassed=2;BrowserCommercePassed=4;BrowserRemotePassed=1;BrowserBaselinePreserved=6
        BrowserReports=$browserSummary.ReportDirectory;Migration='NotificationDelivery applied to separate owned database; commerce model preserved'
    }
    $summary|ConvertTo-Json|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
    $summary|ConvertTo-Json|Set-Content artifacts/phase7/verification.json -Encoding UTF8
    Write-Output 'Phase 7 acceptance passed; inspect fresh .NET/browser/security/migration/publication evidence.'
}catch{
    @{Phase7Complete=$false;FailedStage=$stage;RunId=$runId;RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');Reason=$_.Exception.Message}|
        ConvertTo-Json|Set-Content (Join-Path $run 'failed-attempt.json') -Encoding UTF8
    throw
}finally{
    foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])}
    Pop-Location
}

