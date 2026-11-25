param([switch]$CreateInitialMigration)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$previousCliHome = $env:DOTNET_CLI_HOME
$previousPackages = $env:NUGET_PACKAGES
$previousConnection = $env:ConnectionStrings__CommerceFlow
$ef = @('--project', 'src/CommerceFlow.Infrastructure', '--startup-project', 'src/CommerceFlow.API',
        '--context', 'CommerceFlowDbContext')
function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet stage failed: $($Arguments[0]) (exit $LASTEXITCODE)" }
}
Push-Location $root
try {
    $env:DOTNET_CLI_HOME = Join-Path $root '.local'
    $env:NUGET_PACKAGES = Join-Path $root '.local/packages'
    $env:ConnectionStrings__CommerceFlow = 'Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
    New-Item -ItemType Directory -Force artifacts/phase2 | Out-Null
    Invoke-DotNet -Arguments @('restore', 'CommerceFlow.sln', '--source', 'https://api.nuget.org/v3/index.json')
    # Listing vulnerabilities does not itself fail when vulnerabilities are found.
    # Audit all direct/transitive packages, retain the JSON, and gate before SQL changes.
    $auditOutput = & dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1 --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE -ne 0) { throw 'Dependency vulnerability scan failed; no clean audit is claimed.' }
    $auditText = $auditOutput -join [Environment]::NewLine
    $audit = $auditText | ConvertFrom-Json
    $auditText | Set-Content artifacts/phase2/vulnerabilities.json -Encoding UTF8
    if (-not $audit.projects) { throw 'Dependency audit produced no project results.' }
    if ($audit.problems -or $audit.logs) { throw 'Dependency audit reported problems; review its JSON report.' }
    $vulnerablePackages = @(
        foreach ($project in $audit.projects) {
            foreach ($framework in $project.frameworks) {
                foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages)) {
                    if ($package -and $package.vulnerabilities) { $package }
                }
            }
        }
    )
    if ($vulnerablePackages.Count -gt 0) {
        throw 'Dependency audit found vulnerabilities. Review artifacts/phase2/vulnerabilities.json.'
    }

    Invoke-DotNet -Arguments @('tool', 'restore')
    Invoke-DotNet -Arguments @('build', 'CommerceFlow.sln', '--no-restore')
    $snapshot = 'src/CommerceFlow.Infrastructure/Persistence/Migrations/CommerceFlowDbContextModelSnapshot.cs'
    if (-not (Test-Path -LiteralPath $snapshot)) {
        if (-not $CreateInitialMigration) {
            throw 'No initial migration exists. Rerun with -CreateInitialMigration to scaffold it using EF.'
        }
        Invoke-DotNet -Arguments (@('ef', 'migrations', 'add', 'InitialPersistence', '--output-dir',
            'Persistence/Migrations', '--no-build') + $ef)
        # Recompile the newly generated migration before applying or testing it.
        Invoke-DotNet -Arguments @('build', 'CommerceFlow.sln', '--no-restore')
    }
    Invoke-DotNet -Arguments (@('ef', 'migrations', 'script', '--idempotent',
        '--output', 'artifacts/phase2/migrations.sql', '--no-build') + $ef)
    Invoke-DotNet -Arguments (@('ef', 'database', 'update', '--no-build') + $ef)
    Invoke-DotNet -Arguments @('run', '--project', 'src/CommerceFlow.API', '--no-build',
        '--no-launch-profile', '--', '--environment', 'Development', '--seed=true')
    # Unique run directory prevents old reports being mistaken for this execution.
    $run = Join-Path 'artifacts/phase2' ('tests-' + [Guid]::NewGuid().ToString('N'))
    Invoke-DotNet -Arguments @('test', 'CommerceFlow.sln', '--no-build', '--no-restore',
        '--logger', 'trx;LogFilePrefix=phase2', '--results-directory', $run)
    & ./scripts/verify-foundation.ps1
    if (-not $?) { throw 'Host smoke checks failed.' }
    $passed = 0
    $failed = 0
    foreach ($report in Get-ChildItem -LiteralPath $run -Filter *.trx) {
        [xml]$trx = Get-Content -LiteralPath $report.FullName
        $passed += [int]$trx.TestRun.ResultSummary.Counters.passed
        $failed += [int]$trx.TestRun.ResultSummary.Counters.failed
    }
    if ($passed -eq 0 -or $failed -ne 0) { throw 'No passing test evidence or nonzero failed count.' }
    @{
        CompletedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
        Build = 'Passed'
        PackageAudit = 'No known vulnerabilities reported'
        PackageAuditReport = 'artifacts/phase2/vulnerabilities.json'
        Migration = 'Generated/applied'
        TestsPassed = $passed
        TestsFailed = $failed
        TestReports = $run
        HostSmoke = 'Passed'
    } | ConvertTo-Json | Set-Content artifacts/phase2/verification.json -Encoding UTF8
    Write-Output 'Phase 2 verification completed. Share artifacts/phase2/verification.json and any failures.'
}
finally {
    $env:DOTNET_CLI_HOME = $previousCliHome
    $env:NUGET_PACKAGES = $previousPackages
    $env:ConnectionStrings__CommerceFlow = $previousConnection
    Pop-Location
}





