$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'phase8-fixtures.ps1')
. (Join-Path $PSScriptRoot 'phase8-cleanup.ps1')
$runId=[Guid]::NewGuid().ToString('N');$run=Join-Path $root ('artifacts/phase8/acceptance-'+$runId)
$project='cfphase8-'+$runId;$compose=@('compose','-p',$project,'-f',(Join-Path $root 'infra/rabbitmq/compose.yml'))
$started=$false;$stage='Preflight';$cleanupPassed=$false
$names=@('DOTNET_CLI_HOME','NUGET_PACKAGES','Commerce__ProcessingProfile','Messaging__Enabled','ConnectionStrings__CommerceFlow','ConnectionStrings__Notifications','ConnectionStrings__Inventory','ConnectionStrings__Payments','Jwt__SigningKey','Notifications__SigningKey','Notifications__DeliveryProfile','CF_RABBIT_USER','CF_RABBIT_PASSWORD','CF_RABBIT_IMAGE','CF_TEST_RABBIT_SETUP_URI','CF_TEST_RABBIT_MANAGEMENT_URL','CF_TEST_BROKER_PROJECT','CF_TEST_BROKER_CONTAINER','CF_TEST_PROCESS_ARTIFACTS')
$previous=@{};foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
function Read-P8Cases([string]$Directory){
    $cases=@();foreach($file in Get-ChildItem -LiteralPath $Directory -Filter *.trx){[xml]$trx=Get-Content -LiteralPath $file.FullName;$cases+=@($trx.TestRun.Results.UnitTestResult)}
    return $cases
}
Push-Location $root
try {
    New-Item -ItemType Directory -Force $run|Out-Null
    $baseline=Get-Content docs/phase8/baseline-test-identities.json -Raw|ConvertFrom-Json
    if(@($baseline.DotNetCases).Count -ne 295 -or @($baseline.CommerceBrowserCases).Count -ne 4 -or @($baseline.RemoteBrowserCases).Count -ne 1 -or @($baseline.VariantBrowserCases).Count -ne 2){throw 'Accepted identity manifest is incomplete.'}
    $env:DOTNET_CLI_HOME=Join-Path $root '.local';$env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $env:Commerce__ProcessingProfile='Atomic';$env:Messaging__Enabled='true';$env:Notifications__DeliveryProfile='Local'
    $env:ConnectionStrings__CommerceFlow='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    $env:ConnectionStrings__Notifications='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    $env:ConnectionStrings__Inventory='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowInventory;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    $env:ConnectionStrings__Payments='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowPayments;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    $env:Jwt__SigningKey=New-P8Key;$env:Notifications__SigningKey=New-P8Key
    # Complete audited restore is required; no --ignore-failed-sources or audit suppression.
    $stage='Cleanup safety checks'
    & ./tests/CommerceFlow.ScriptTests/Phase8Cleanup.Tests.ps1
    if(-not $?){throw 'Cleanup safety regression checks failed.'}
    $stage='Audited restore and dependency scan'
    Invoke-P8DotNet -Arguments @('restore','CommerceFlow.sln','--source','https://api.nuget.org/v3/index.json')
    $audit=& dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1 --source https://api.nuget.org/v3/index.json
    if($LASTEXITCODE -ne 0){throw 'NuGet vulnerability scan failed.'}
    $audit -join [Environment]::NewLine|Set-Content (Join-Path $run 'vulnerabilities.json') -Encoding UTF8
    $parsed=($audit -join [Environment]::NewLine)|ConvertFrom-Json
    $projectCount=[regex]::Matches([IO.File]::ReadAllText((Join-Path $root 'CommerceFlow.sln')),'(?m)^Project\([^\r\n]+\.csproj"').Count
    if($projectCount -lt 22 -or @($parsed.projects).Count -ne $projectCount -or $parsed.logs -or $parsed.problems){throw 'Audit must cover every solution project without warnings.'}
    foreach($p in $parsed.projects){foreach($framework in $p.frameworks){foreach($package in @($framework.topLevelPackages)+@($framework.transitivePackages)){if($package -and $package.vulnerabilities){throw 'Known vulnerable dependency found.'}}}}
    $stage='Build and owned model checks'
    Invoke-P8DotNet -Arguments @('tool','restore');Invoke-P8DotNet -Arguments @('build','CommerceFlow.sln','--no-restore','-m:1')
    $models=@(
        @{Name='commerce';Args=@('--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')},
        @{Name='inventory';Args=@('--project','src/CommerceFlow.Inventory.Infrastructure','--startup-project','src/CommerceFlow.Inventory.API','--context','InventoryDbContext')},
        @{Name='payments';Args=@('--project','src/CommerceFlow.Payments.Infrastructure','--startup-project','src/CommerceFlow.Payments.API','--context','PaymentsDbContext')},
        @{Name='notifications';Args=@('--project','src/CommerceFlow.Notifications.Infrastructure','--startup-project','src/CommerceFlow.Notifications.Worker','--context','NotificationDbContext')}
    )
    foreach($model in $models){
        Invoke-P8DotNet -Arguments (@('ef','migrations','has-pending-model-changes','--no-build')+$model.Args)
        Invoke-P8DotNet -Arguments (@('ef','migrations','script','--idempotent','--output',(Join-Path $run ($model.Name+'-migrations.sql')),'--no-build')+$model.Args)
    }
    $stage='Independent service publication'
    foreach($owner in @('Inventory','Payments','Notifications')){
        $hostName=if($owner -eq 'Notifications'){'CommerceFlow.Notifications.Worker'}else{'CommerceFlow.'+$owner+'.API'}
        $publish=Join-Path $run ($owner.ToLowerInvariant()+'-publish')
        Invoke-P8DotNet -Arguments @('publish',('src/'+$hostName),'--configuration','Debug','--no-build','--no-restore','--output',$publish)
        if(-not(Test-Path (Join-Path $publish ($hostName+'.dll')))){throw 'Independent service entrypoint missing.'}
        $forbiddenFiles=@('CommerceFlow.API.dll','CommerceFlow.Infrastructure.dll','CommerceFlow.Application.dll','CommerceFlow.Web.dll')
        if($owner -eq 'Notifications'){$forbiddenFiles+=@('CommerceFlow.Domain.dll','CommerceFlow.Messaging.dll','CommerceFlow.Transport.RabbitMQ.dll','CommerceFlow.Inventory.Infrastructure.dll','CommerceFlow.Payments.Infrastructure.dll')}
        foreach($forbidden in $forbiddenFiles){if(Test-Path (Join-Path $publish $forbidden)){throw "Foreign commerce implementation in $owner publication: $forbidden"}}
        $other=if($owner -eq 'Inventory'){'Payments'}else{'Inventory'}
        if(Test-Path (Join-Path $publish ('CommerceFlow.'+$other+'.Infrastructure.dll'))){throw 'Cross-owner persistence dependency found.'}
    }
    # Existing Atomic databases only receive forward, additive commerce migrations.
    # Extracted service migrations are exercised in generated test/browser DBs below.
    $stage='Atomic and notification migration compatibility'
    foreach($model in @($models[0],$models[3])){Invoke-P8DotNet -Arguments (@('ef','database','update','--no-build')+$model.Args)}
    Invoke-P8DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true')
    $stage='Isolated RabbitMQ preflight and pinned image'
    & docker info --format '{{.OSType}}'|Set-Content (Join-Path $run 'docker-engine.txt') -Encoding UTF8
    if($LASTEXITCODE -ne 0 -or (Get-Content (Join-Path $run 'docker-engine.txt') -Raw).Trim() -ne 'linux'){throw 'A running Docker Linux-container engine is required.'}
    & docker pull rabbitmq:4.3.7-management
    if($LASTEXITCODE -ne 0){throw 'Supported broker image pull failed.'}
    $digests=& docker image inspect rabbitmq:4.3.7-management --format '{{json .RepoDigests}}'
    if($LASTEXITCODE -ne 0){throw 'Broker image digest unavailable.'}
    $digest=@(($digests|ConvertFrom-Json)|Where-Object {$_ -match '^rabbitmq@sha256:[a-f0-9]{64}$'})|Select-Object -First 1
    if(-not $digest){throw 'A concrete official RabbitMQ image digest is required.'}
    $env:CF_RABBIT_IMAGE=$digest;$env:CF_RABBIT_USER='cf_setup_'+$runId;$env:CF_RABBIT_PASSWORD=(New-P8Key).Replace('/','_').Replace('+','-').TrimEnd('=')
    # Compose cleanup needs its required variables even for an older project.
    Remove-P8FailedBrokerFixtures -Root $root -CurrentRunId $runId
    foreach($port in @(18872,18873)){if(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue){throw "Broker fixture port already in use: $port"}}
    @{Image=$digest;Tag='rabbitmq:4.3.7-management';CpuLimit=1.5;MemoryLimitMiB=768;Project=$project}|ConvertTo-Json|Set-Content (Join-Path $run 'broker-fixture.json') -Encoding UTF8
    $started=$true
    & docker @compose up -d --wait --wait-timeout 180
    if($LASTEXITCODE -ne 0){throw 'Isolated broker did not become healthy.'}
    $env:CF_TEST_RABBIT_SETUP_URI='amqp://'+$env:CF_RABBIT_USER+':'+$env:CF_RABBIT_PASSWORD+'@127.0.0.1:18872/cf_setup'
    $env:CF_TEST_RABBIT_MANAGEMENT_URL='http://127.0.0.1:18873/'
    $env:CF_TEST_BROKER_PROJECT=$project;$env:CF_TEST_BROKER_CONTAINER=$project+'-rabbitmq-1'
    $env:CF_TEST_PROCESS_ARTIFACTS=Join-Path $run 'worker-logs'
    $stage='Full .NET, SQL, HTTP, RabbitMQ and restart regression'
    $tests=Join-Path $run 'test-results'
    Invoke-P8DotNet -Arguments @('test','CommerceFlow.sln','--no-build','--no-restore','-m:1','--logger','trx;LogFilePrefix=phase8','--results-directory',$tests)
    $cases=@(Read-P8Cases $tests)
    if($cases.Count -lt 361 -or @($cases|Where-Object outcome -ne 'Passed').Count -ne 0){throw 'All baseline and new cases must pass with zero skipped cases.'}
    foreach($name in $baseline.DotNetCases){if(@($cases|Where-Object {$_.testName -ceq $name -and $_.outcome -eq 'Passed'}).Count -ne 1){throw "Accepted test identity missing, duplicated or failing: $name"}}
    $prior=Get-Content docs/phase8/pre-restart-fix-test-identities.json -Raw|ConvertFrom-Json
    if(@($prior.DotNetCases).Count -ne 357){throw 'Pre-fix 357-case identity roster is incomplete.'}
    foreach($name in $prior.DotNetCases){if(@($cases|Where-Object {$_.testName -ceq $name -and $_.outcome -eq 'Passed'}).Count -ne 1){throw "Existing Phase 8 test identity missing, duplicated or failing: $name"}}
    $required=@{CheckoutProcessTests=9;PaymentAuthorizationTests=6;FinancialEvidenceContractTests=1;DistributedParticipantSqlTests=13;DistributedServiceSecurityTests=7;DistributedOwnershipModelTests=5;DistributedBrowserHttpTests=3;DistributedRabbitTests=18;BrokerFixtureContractTests=4}
    foreach($entry in $required.GetEnumerator()){if(@($cases|Where-Object {$_.testName -like ('*.'+$entry.Key+'.*')}).Count -ne $entry.Value){throw "Required Phase 8 scenario evidence incomplete: $($entry.Key)"}}
    $stage='Atomic API and Web smoke regression'
    & ./scripts/verify-foundation.ps1
    if(-not $?){throw 'Atomic host smoke failed.'}
    $stage='All seven preserved browser cases and npm audit'
    $since=[DateTimeOffset]::UtcNow
    & ./scripts/verify-browser.ps1 -Phase '8'
    if(-not $?){throw 'Baseline browser workflows failed.'}
    $browser=Get-Content artifacts/phase8/browser-latest.json -Raw|ConvertFrom-Json
    if($browser.Passed -ne $true -or [DateTimeOffset]::Parse($browser.CompletedAtUtc) -lt $since){throw 'Fresh baseline browser evidence required.'}
    $commerce=Get-Content (Join-Path $browser.ReportDirectory 'browser-verification.json') -Raw|ConvertFrom-Json
    $remote=Get-Content (Join-Path $browser.ReportDirectory 'remote-browser-verification.json') -Raw|ConvertFrom-Json
    $variant=Get-Content (Join-Path $browser.ReportDirectory 'variant-tests.tap') -Raw
    if($commerce.Passed -ne $true -or @($commerce.Cases).Count -ne 4 -or $remote.Passed -ne $true -or @($remote.Cases).Count -ne 1){throw 'Seven-case browser regression evidence incomplete.'}
    foreach($name in $baseline.CommerceBrowserCases){if($name -cnotin $commerce.Cases){throw "Browser identity missing: $name"}}
    foreach($name in $baseline.RemoteBrowserCases){if($name -cnotin $remote.Cases){throw "Remote browser identity missing: $name"}}
    foreach($name in $baseline.VariantBrowserCases){if(-not $variant.Contains($name)){throw "Variant browser identity missing: $name"}}
    foreach($pattern in @('(?m)^# pass 2\s*$','(?m)^# fail 0\s*$','(?m)^# skipped 0\s*$','(?m)^# cancelled 0\s*$')){if($variant -notmatch $pattern){throw 'Both variant cases must pass without skips/cancellations.'}}
    $stage='Distributed commerce real browser acceptance'
    $since=[DateTimeOffset]::UtcNow
    & ./scripts/verify-distributed-browser.ps1
    if(-not $?){throw 'Distributed browser acceptance failed.'}
    $distributed=Get-Content artifacts/phase8/distributed-browser-latest.json -Raw|ConvertFrom-Json
    if($distributed.Passed -ne $true -or [DateTimeOffset]::Parse($distributed.CompletedAtUtc) -lt $since){throw 'Fresh distributed browser evidence required.'}
    $journeys=Get-Content (Join-Path $distributed.ReportDirectory 'distributed-browser-verification.json') -Raw|ConvertFrom-Json
    foreach($name in @('distributed-confirm-refund-ownership','distributed-decline-and-settle','distributed-broker-recovery-administration','distributed-last-unit-contention','distributed-pending-expiry')){if($name -cnotin $journeys.Cases){throw "Distributed browser scenario missing: $name"}}
    $stage='Resource evidence and fixture cleanup'
    & docker stats --no-stream --format '{{json .}}' $env:CF_TEST_BROKER_CONTAINER|Set-Content (Join-Path $run 'broker-resources.jsonl') -Encoding UTF8
    if($LASTEXITCODE -ne 0){throw 'Broker resource observation failed.'}
    $cleanup=Remove-P8OwnedBroker -Root $root -Project $project -RunId $runId -ReportDirectory $run
    $started=$false
    if(-not $cleanup.Passed){throw 'Owned broker fixture cleanup failed; inspect cleanup.json.'}
    $cleanupPassed=$true
    $summary=@{Phase8Complete=$true;RunId=$runId;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');Build='Passed';PackageAudit='No known vulnerabilities reported';AuditedProjects=$projectCount;PackageAuditReport=(Join-Path $run 'vulnerabilities.json');TestsPassed=$cases.Count;TestsFailed=0;TestsNotExecuted=0;BaselineTestsPreserved=295;TestReports=$tests;BrowserAcceptance='Passed';BrowserBaselinePreserved=7;BrowserDistributedPassed=5;BrowserReports=$browser.ReportDirectory;DistributedBrowserReports=$distributed.ReportDirectory;HostSmoke='Passed';IndependentServicesPublish='Passed';OwnedMigrations='Passed in real SQL fixtures; models aligned';RabbitMQ='Confirmed routing, durable replay, ACLs, retries, quarantine, compensation, reconciliation and process/broker restart passed';BrokerImage=$digest;FixtureCleanup='Passed'}
    $summary|ConvertTo-Json -Depth 5|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
    $summary|ConvertTo-Json -Depth 5|Set-Content artifacts/phase8/verification.json -Encoding UTF8
    Write-Output 'Phase 8 acceptance passed. Review fresh SQL, broker, browser, migration and security evidence before updating project status.'
}catch{
    $originalFailure=$_
    try{
        $reported=@();$testDirectory=Join-Path $run 'test-results'
        if(Test-Path -LiteralPath $testDirectory){$reported=@(Read-P8Cases $testDirectory)}
        $failed=@($reported|Where-Object outcome -eq 'Failed'|ForEach-Object {
            @{Name=$_.testName;Message=[string]$_.Output.ErrorInfo.Message;StackTrace=[string]$_.Output.ErrorInfo.StackTrace}
        })
        ConvertTo-Json -InputObject $failed -Depth 6|Set-Content (Join-Path $run 'failed-tests.json') -Encoding UTF8
        @{Phase8Complete=$false;RunId=$runId;FailedStage=$stage;RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');Reason=$originalFailure.Exception.Message;OriginalError=$originalFailure.ToString();OriginalException=$originalFailure.Exception.ToString();OriginalScriptStack=$originalFailure.ScriptStackTrace;
            TestsExecuted=$reported.Count;TestsPassed=@($reported|Where-Object outcome -eq 'Passed').Count;TestsFailed=$failed.Count;TestsNotExecuted=@($reported|Where-Object outcome -ne 'Passed'|Where-Object outcome -ne 'Failed').Count;FailedTestsReport=(Join-Path $run 'failed-tests.json')}|
            ConvertTo-Json -Depth 6|Set-Content (Join-Path $run 'failed-attempt.json') -Encoding UTF8
    }catch{Write-Warning 'Could not persist all failure evidence; the original exception will still be rethrown.'}
    throw $originalFailure
}finally{
    try{
        if($started){
            try{
                $cleanup=Remove-P8OwnedBroker -Root $root -Project $project -RunId $runId -ReportDirectory $run
                if(-not $cleanup.Passed){Write-Warning 'Generated broker cleanup failed; inspect cleanup.json. The primary failure is retained.'}
            }catch{Write-Warning 'Generated broker cleanup raised an error; the primary failure is retained.'}
        }
    }finally{foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])};Pop-Location}
}