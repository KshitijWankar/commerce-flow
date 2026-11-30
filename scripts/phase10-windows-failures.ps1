#requires -Version 5.1
[CmdletBinding()]
param([string]$FailureEvidence='artifacts/phase10/windows-regression-rerun.json')
$ErrorActionPreference='Stop'
if($env:OS -ne 'Windows_NT'){throw 'This focused checkpoint requires Windows LocalDB.'}
if($env:CF_TEST_SQL_CONNECTION_FILE){throw 'Windows failure investigation must use LocalDB, not a configured container fixture.'}
$root=Split-Path $PSScriptRoot -Parent
$run=Join-Path $root ('artifacts/phase10/windows-focused-'+[Guid]::NewGuid().ToString('N'))
$names=@('DOTNET_CLI_HOME','NUGET_PACKAGES','MSBUILDDISABLENODEREUSE','DOTNET_CLI_USE_MSBUILD_SERVER','UseSharedCompilation','Commerce__ProcessingProfile','Messaging__Enabled','Jwt__SigningKey','Notifications__SigningKey','Notifications__DeliveryProfile','Cache__Mode','Notifications__CommerceEnabled','Observability__Enabled','Resilience__ReadPoliciesEnabled')
$saved=@{};foreach($name in $names){$saved[$name]=[Environment]::GetEnvironmentVariable($name)}
$passed=$false;$cases=@();$expected=@()
Push-Location $root
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    $source=Get-Content -LiteralPath $FailureEvidence -Raw|ConvertFrom-Json
    $expected=@($source.FailedIdentities)
    if($expected.Count -ne 10 -or @($expected|Sort-Object -Unique).Count -ne 10 -or @($expected|Where-Object {$_ -cnotmatch '^CommerceFlow\.IntegrationTests\.[A-Za-z0-9_]+\.[A-Za-z0-9_]+(\(.*\))?$'}).Count){throw 'Expected the ten saved Windows regression identities.'}
    $memory=Get-CimInstance Win32_OperatingSystem
    $available=[long]$memory.FreePhysicalMemory*1024
    @{AvailableBytes=$available;RequiredAvailableBytes=1GB;RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $run 'host-memory.json') -Encoding UTF8
    if($available -lt 1GB){throw 'Focused single-process SQL verification requires at least 1 GiB available host RAM.'}
    $env:DOTNET_CLI_HOME=Join-Path $root '.local';$env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_USE_MSBUILD_SERVER='0';$env:UseSharedCompilation='false'
    $env:Commerce__ProcessingProfile='Atomic';$env:Messaging__Enabled='true';$env:Notifications__DeliveryProfile='Local'
    $env:Cache__Mode='Disabled';$env:Notifications__CommerceEnabled='false';$env:Observability__Enabled='false';$env:Resilience__ReadPoliciesEnabled='false'
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{foreach($name in @('Jwt__SigningKey','Notifications__SigningKey')){$bytes=New-Object byte[] 64;$rng.GetBytes($bytes);[Environment]::SetEnvironmentVariable($name,[Convert]::ToBase64String($bytes))}}finally{$rng.Dispose()}
    # Include every data row of the affected theories, not just the failed rows.
    $methods=@($expected|ForEach-Object {($_ -split '\(',2)[0]}|Sort-Object -Unique)
    $filter=($methods|ForEach-Object {'FullyQualifiedName='+$_}) -join '|'
    & dotnet test tests/CommerceFlow.IntegrationTests --no-build --no-restore --settings tests/phase10-sequential.runsettings --filter $filter --logger 'trx;LogFileName=focused.trx' --results-directory $run
    $testExit=$LASTEXITCODE
    . ./scripts/phase9-test-evidence.ps1
    $cases=@(Read-P9Cases $run)
    if($testExit -ne 0 -or -not $cases.Count -or @($cases|Where-Object outcome -cne 'Passed').Count){throw 'Focused Windows cases did not all pass.'}
    if(@($cases|Group-Object testName|Where-Object Count -ne 1).Count){throw 'Duplicate focused identities.'}
    foreach($name in $expected){if(@($cases|Where-Object {$_.testName -ceq $name -and $_.outcome -ceq 'Passed'}).Count -ne 1){throw 'A previously failed identity is absent or failing.'}}
    $passed=$true
}finally{
    @{Passed=$passed;Phase10Complete=$false;ExpectedPreviouslyFailed=$expected.Count;Results=$cases.Count;PassedResults=@($cases|Where-Object outcome -ceq 'Passed').Count;FailedResults=@($cases|Where-Object outcome -ceq 'Failed').Count;NotPassedResults=@($cases|Where-Object outcome -cne 'Passed').Count;Settings='tests/phase10-sequential.runsettings';FailureEvidence=$FailureEvidence;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $run 'summary.json') -Encoding UTF8
    foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$saved[$name])}
    Pop-Location
    Write-Output ('Focused evidence: '+$run)
}
