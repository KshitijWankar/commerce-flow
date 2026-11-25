param([switch]$CreateCommerceMigration)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$previousHome=$env:DOTNET_CLI_HOME
$previousPackages=$env:NUGET_PACKAGES
$previousConnection=$env:ConnectionStrings__CommerceFlow
$previousKey=$env:Jwt__SigningKey
$ef=@('--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')
function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet stage failed: $($Arguments[0]) (exit $LASTEXITCODE)" }
}
Push-Location $root
try {

    # Require the accepted Phase 4 baseline and preserve every one of its test cases.
    $phase4BaselineReport=Join-Path $root 'artifacts/phase4/verification.json'
    if (-not (Test-Path -LiteralPath $phase4BaselineReport)) { throw 'Verified Phase 4 completion evidence is required.' }
    $phase4Baseline=Get-Content -LiteralPath $phase4BaselineReport -Raw | ConvertFrom-Json
    if ($phase4Baseline.Phase4Acceptance -ne 'Commerce tests passed' -or
        $phase4Baseline.TestsPassed -ne 156 -or $phase4Baseline.Build -ne 'Passed' -or $phase4Baseline.HostSmoke -ne 'Passed' -or
        $phase4Baseline.TestsFailed -ne 0 -or $phase4Baseline.TestsNotExecuted -ne 0 -or
        $phase4Baseline.PackageAudit -ne 'No known vulnerabilities reported') {
        throw 'Phase 4 acceptance is incomplete. Run verify-phase4.ps1 and review its completion tests first.'
    }
    $oldResults=@()
    foreach ($report in Get-ChildItem -LiteralPath (Join-Path $root $phase4Baseline.TestReports) -Filter *.trx) {
        [xml]$trx=Get-Content -LiteralPath $report.FullName
        $oldResults+=@($trx.TestRun.Results.UnitTestResult)
    }
    $completionCases=@($oldResults | Where-Object { $_.testName -like '*Phase3CompletionSqlTests*' })
    if ($completionCases.Count -eq 0 -or @($completionCases | Where-Object outcome -ne 'Passed').Count -gt 0) {
        throw 'Phase 4 completion SQL evidence is missing or failing.'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $root 'tests/CommerceFlow.IntegrationTests/Phase4CommerceSqlTests.cs'))) {
        throw 'Phase 4 commerce implementation/tests are not present yet. No database change was attempted.'
    }

    # Preserve the latest accepted Phase 5 milestone as well as the original Phase 4 suite.
    $milestonePath=Join-Path $root 'artifacts/phase5/verification.json'
    if(-not(Test-Path -LiteralPath $milestonePath)){throw 'The accepted 172-case Phase 5 milestone report is required.'}
    $milestone=Get-Content -LiteralPath $milestonePath -Raw | ConvertFrom-Json
    if($milestone.TestsPassed -lt 172 -or $milestone.TestsFailed -ne 0 -or $milestone.TestsNotExecuted -ne 0 -or
        $milestone.Build -ne 'Passed' -or $milestone.HostSmoke -ne 'Passed' -or
        $milestone.PackageAudit -ne 'No known vulnerabilities reported'){throw 'Phase 5 baseline evidence is incomplete.'}
    $milestoneResults=@()
    foreach($report in Get-ChildItem -LiteralPath (Join-Path $root $milestone.TestReports) -Filter *.trx){
        [xml]$trx=Get-Content -LiteralPath $report.FullName
        $milestoneResults+=@($trx.TestRun.Results.UnitTestResult)
    }
    if($milestoneResults.Count -ne $milestone.TestsPassed -or
        @($milestoneResults | Where-Object outcome -ne 'Passed').Count -ne 0){throw 'Phase 5 baseline TRX evidence is incomplete.'}

    $env:DOTNET_CLI_HOME=Join-Path $root '.local'
    $env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $env:ConnectionStrings__CommerceFlow='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    # Temporary verification key only; never printed or committed.
    if ([string]::IsNullOrWhiteSpace($env:Jwt__SigningKey)) {
        [byte[]]$keyBytes=New-Object byte[] 32
        $rng=[System.Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($keyBytes) } finally { $rng.Dispose() }
        $env:Jwt__SigningKey=[Convert]::ToBase64String($keyBytes)
    }
    New-Item -ItemType Directory -Force artifacts/phase5 | Out-Null
    Invoke-DotNet -Arguments @('restore','CommerceFlow.sln','--source','https://api.nuget.org/v3/index.json')
    $auditOutput=& dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1 --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE -ne 0) { throw 'Vulnerability scan failed; no clean audit claimed.' }
    $auditText=$auditOutput -join [Environment]::NewLine
    $auditText | Set-Content artifacts/phase5/vulnerabilities.json -Encoding UTF8
    $audit=$auditText | ConvertFrom-Json
    if (@($audit.projects).Count -ne 8 -or $audit.problems -or $audit.logs) { throw 'Audit incomplete; inspect its report.' }
    foreach ($project in $audit.projects) {
        foreach ($framework in $project.frameworks) {
            foreach ($package in @($framework.topLevelPackages)+@($framework.transitivePackages)) {
                if ($package -and $package.vulnerabilities) { throw 'Known vulnerable dependency found; inspect the audit report.' }
            }
        }
    }
    Invoke-DotNet -Arguments @('tool','restore')
    Invoke-DotNet -Arguments @('build','CommerceFlow.sln','--no-restore')
    $migration=Get-ChildItem src/CommerceFlow.Infrastructure/Persistence/Migrations -Filter '*_Phase4Commerce.cs'
    if (-not $migration) {
        if (-not $CreateCommerceMigration) { throw 'Rerun with -CreateCommerceMigration to generate the additive migration.' }
        Invoke-DotNet -Arguments (@('ef','migrations','add','Phase4Commerce','--output-dir','Persistence/Migrations','--no-build')+$ef)
        Invoke-DotNet -Arguments @('build','CommerceFlow.sln','--no-restore')
    }
    Invoke-DotNet -Arguments (@('ef','migrations','has-pending-model-changes','--no-build')+$ef)
    Invoke-DotNet -Arguments (@('ef','migrations','script','--idempotent','--output','artifacts/phase5/migrations.sql','--no-build')+$ef)
    Invoke-DotNet -Arguments (@('ef','database','update','--no-build')+$ef)
    Invoke-DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true')
    $run=Join-Path 'artifacts/phase5' ('commerce-tests-'+[Guid]::NewGuid().ToString('N'))
    Invoke-DotNet -Arguments @('test','CommerceFlow.sln','--no-build','--no-restore','--logger','trx;LogFilePrefix=phase5-storefront','--results-directory',$run)
    & ./scripts/verify-foundation.ps1
    if (-not $?) { throw 'Host smoke checks failed.' }
    $passed=0; $failed=0; $notExecuted=0; $results=@()
    foreach ($report in Get-ChildItem -LiteralPath $run -Filter *.trx) {
        [xml]$trx=Get-Content -LiteralPath $report.FullName
        $passed += [int]$trx.TestRun.ResultSummary.Counters.passed
        $failed += [int]$trx.TestRun.ResultSummary.Counters.failed
        $notExecuted += [int]$trx.TestRun.ResultSummary.Counters.notExecuted
        $results += @($trx.TestRun.Results.UnitTestResult)
    }
    if ($passed -lt 208 -or $failed -ne 0 -or $notExecuted -ne 0) { throw 'Full passing test evidence required.' }
    foreach ($class in @('SqlServerPersistenceTests','SqlCatalogQueryTests','IdentityManagementSqlTests','AuthenticationHttpTests','Phase3CompletionSqlTests','PasswordRecoveryHttpTests','Phase4CommerceSqlTests','Phase4CommerceHttpSqlTests','Phase4AuthorizationHttpTests','CommerceRuleTests','StorefrontHttpTests','BrowserSessionTests','BrowserAuthenticationHttpTests','BrowserAccountFormsHttpTests','AdministrationAuthorizationHttpTests','AdministrationReportsSqlTests','CheckoutRetryHttpTests','CustomerCommerceMvcSqlTests','AdministrativeStockRulesTests','ProductImageRulesTests','AdminEditorHttpTests','AdminMutationAuthorizationHttpTests','AdminEditingMvcSqlTests','DevelopmentOrderDemoSqlTests')) {
        $cases=@($results | Where-Object { $_.testName -like "*$class*" })
        if ($cases.Count -eq 0 -or @($cases | Where-Object outcome -ne 'Passed').Count -gt 0) {
            throw "Missing or failing required tests: $class"
        }
    }
    # A green subset must never silently replace the accepted 156-case baseline.
    if ($oldResults.Count -ne 156 -or @($oldResults | Where-Object outcome -ne 'Passed').Count -ne 0) {
        throw 'Expected the inspected 156-case passing Phase 4 baseline.'
    }
    foreach ($old in $oldResults) {
        $matching=@($results | Where-Object { $_.testName -eq $old.testName -and $_.outcome -eq 'Passed' })
        if ($matching.Count -ne 1) { throw "Baseline case missing, duplicated or failing: $($old.testName)" }
    }
    foreach ($scenario in @(
        'Concurrent_checkout_of_last_unit_has_one_winner_and_no_overselling',
        'Insufficient_multi_line_checkout_rolls_back_and_same_key_can_retry_after_restock',
        'Successful_payment_replays_concurrently_without_duplicate_charge_or_capture',
        'Failed_payment_releases_every_line_once_and_cannot_be_refunded',
        'Reservation_expiry_at_exact_deadline_restores_inventory_and_fails_pending_payment',
        'Captured_pre_fulfillment_cancellation_or_refund_returns_full_amount_and_stock_once',
        'Receipt_database_failure_rolls_back_checkout_cart_stock_order_and_ledger_then_retry_recovers',
        'Receipt_failure_during_payment_rolls_back_capture_and_retry_succeeds',
        'Additive_commerce_migration_preserves_existing_orders_reservations_and_ledger',
        'Real_identity_checkout_payment_refund_and_http_ownership_rules'
    )) {
        $cases=@($results | Where-Object { $_.testName -like "*.$scenario*" })
        if ($cases.Count -eq 0 -or @($cases | Where-Object outcome -ne 'Passed').Count -ne 0) {
            throw "Critical acceptance scenario missing or failing: $scenario"
        }
    }

    foreach($old in $milestoneResults){
        $matching=@($results | Where-Object {$_.testName -ceq $old.testName -and $_.outcome -eq 'Passed'})
        if($matching.Count -ne 1){throw "Accepted Phase 5 case missing, duplicated or failing: $($old.testName)"}
    }


    $browserStarted=[DateTimeOffset]::UtcNow
    & ./scripts/verify-browser.ps1
    if(-not $?){throw 'Browser acceptance failed.'}
    $browser=Get-Content -LiteralPath 'artifacts/phase5/browser-latest.json' -Raw|ConvertFrom-Json
    if($browser.Passed -ne $true -or [DateTimeOffset]::Parse($browser.CompletedAtUtc) -lt $browserStarted){throw 'Fresh real browser evidence is required.'}

    @{
        CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')
        PackageAudit='No known vulnerabilities reported'; Build='Passed'; HostSmoke='Passed'
        Phase5Milestone='Complete frontend and administration'; Phase5Complete=$true; BrowserAcceptance='Passed'; BrowserReports=$browser.ReportDirectory; BaselineTestsPreserved=$milestoneResults.Count; Phase4BaselineTestsPreserved=156
        Migration='Phase5Administration and Phase5ProductImages applied'; TestsPassed=$passed; TestsFailed=$failed
        TestsNotExecuted=$notExecuted; TestReports=$run
        PackageAuditReport='artifacts/phase5/vulnerabilities.json'
    } | ConvertTo-Json | Set-Content artifacts/phase5/verification.json -Encoding UTF8
    Write-Output 'Complete Phase 5 acceptance passed; inspect artifacts/phase5/verification.json and TRX reports.'
} finally {
    $env:DOTNET_CLI_HOME=$previousHome; $env:NUGET_PACKAGES=$previousPackages
    $env:ConnectionStrings__CommerceFlow=$previousConnection; $env:Jwt__SigningKey=$previousKey
    Pop-Location
}














