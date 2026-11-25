param([switch]$CreateIdentityMigration)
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
    New-Item -ItemType Directory -Force artifacts/phase3 | Out-Null
    Invoke-DotNet -Arguments @('restore','CommerceFlow.sln','--source','https://api.nuget.org/v3/index.json')
    $auditOutput=& dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1 --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE -ne 0) { throw 'Vulnerability scan failed; no clean audit claimed.' }
    $auditText=$auditOutput -join [Environment]::NewLine
    $auditText | Set-Content artifacts/phase3/vulnerabilities.json -Encoding UTF8
    $audit=$auditText | ConvertFrom-Json
    if (-not $audit.projects -or $audit.problems -or $audit.logs) { throw 'Audit incomplete; inspect its report.' }
    foreach ($project in $audit.projects) {
        foreach ($framework in $project.frameworks) {
            foreach ($package in @($framework.topLevelPackages)+@($framework.transitivePackages)) {
                if ($package -and $package.vulnerabilities) { throw 'Known vulnerable dependency found; inspect the audit report.' }
            }
        }
    }
    Invoke-DotNet -Arguments @('tool','restore')
    Invoke-DotNet -Arguments @('build','CommerceFlow.sln','--no-restore')
    $migration=Get-ChildItem src/CommerceFlow.Infrastructure/Persistence/Migrations -Filter '*_IdentityAndAdministration.cs'
    if (-not $migration) {
        if (-not $CreateIdentityMigration) { throw 'Rerun with -CreateIdentityMigration to generate the additive migration.' }
        Invoke-DotNet -Arguments (@('ef','migrations','add','IdentityAndAdministration','--output-dir','Persistence/Migrations','--no-build')+$ef)
        Invoke-DotNet -Arguments @('build','CommerceFlow.sln','--no-restore')
    }
    Invoke-DotNet -Arguments (@('ef','migrations','script','--idempotent','--output','artifacts/phase3/migrations.sql','--no-build')+$ef)
    Invoke-DotNet -Arguments (@('ef','database','update','--no-build')+$ef)
    Invoke-DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true')
    $run=Join-Path 'artifacts/phase3' ('security-tests-'+[Guid]::NewGuid().ToString('N'))
    Invoke-DotNet -Arguments @('test','CommerceFlow.sln','--no-build','--no-restore','--logger','trx;LogFilePrefix=phase3-security','--results-directory',$run)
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
    if ($passed -eq 0 -or $failed -ne 0 -or $notExecuted -ne 0) { throw 'Full passing test evidence required.' }
    foreach ($class in @('SqlServerPersistenceTests','SqlCatalogQueryTests','IdentityManagementSqlTests','AuthenticationHttpTests','Phase3CompletionSqlTests','PasswordRecoveryHttpTests')) {
        $cases=@($results | Where-Object { $_.testName -like "*$class*" })
        if ($cases.Count -eq 0 -or @($cases | Where-Object outcome -ne 'Passed').Count -gt 0) {
            throw "Missing or failing required tests: $class"
        }
    }
    @{
        CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')
        PackageAudit='No known vulnerabilities reported'; Build='Passed'; HostSmoke='Passed'
        Phase3Acceptance='Completion tests passed'
        Migration='IdentityAndAdministration and Phase3Completion applied'; TestsPassed=$passed; TestsFailed=$failed
        TestsNotExecuted=$notExecuted; TestReports=$run
        PackageAuditReport='artifacts/phase3/vulnerabilities.json'
    } | ConvertTo-Json | Set-Content artifacts/phase3/verification.json -Encoding UTF8
    Write-Output 'Identity/management verification completed; inspect artifacts/phase3/verification.json and TRX reports.'
} finally {
    $env:DOTNET_CLI_HOME=$previousHome; $env:NUGET_PACKAGES=$previousPackages
    $env:ConnectionStrings__CommerceFlow=$previousConnection; $env:Jwt__SigningKey=$previousKey
    Pop-Location
}


