#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
if($env:CI -ne 'true' -or $IsWindows){throw 'Run this entry point on an ephemeral Linux x64 CI runner; it installs fixture CA trust for that runner user.'}
$root=Split-Path $PSScriptRoot -Parent
Set-Location $root
. ./scripts/phase8-fixtures.ps1
. ./scripts/phase9-test-evidence.ps1
. ./scripts/phase10-test-evidence.ps1
$id=[Guid]::NewGuid().ToString('N');$project='commerceflow-acceptance-'+$id
$state='.local/phase10-ci-'+$id;$run=Join-Path $root ('artifacts/phase10/linux-'+$id)
New-Item -ItemType Directory -Force $run|Out-Null
$passed=$false;$cleanup=$false
function Checked([string]$Exe,[string[]]$Arguments){& $Exe @Arguments;if($LASTEXITCODE -ne 0){throw ($Exe+' operation failed with exit '+$LASTEXITCODE)}}
try {
    foreach($port in @(14339,18872,18873,18879,7443)){if(Test-P10ListeningPort $port){throw 'An acceptance port is occupied; refusing takeover.'}}
    $engine=& docker info --format '{{.OSType}}';if($LASTEXITCODE -ne 0 -or $engine -ne 'linux'){throw 'Linux Docker engine required.'}
    if([Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -ne 'X64'){throw 'SQL Server acceptance requires Linux x64.'}
    Checked dotnet @('run','--project','tools/CommerceFlow.Deployment','--no-build','--','initialize',(Join-Path $root $state))
    $env:CF_STATE=(Join-Path $root $state);$env:CF_EXPECTED_DEPLOYMENT_ID=[IO.File]::ReadAllText((Join-Path $env:CF_STATE 'deployment-id')).Trim();$env:CF_PROFILE='Distributed';$env:CF_PRIVATE_SUBNET='172.30.110.0/24';$env:CF_GATEWAY_IP='172.30.110.10';$env:CF_CACHE_MODE='Redis';$env:CF_TEST_RUN_ID=$id
    # CI verifies the reviewed immutable artifact; selecting a new vendor CU is
    # an explicit review/remediation operation, not a mutable-tag side effect.
    $env:CF_SQL_IMAGE=(Get-Content infra/compose/images.json -Raw|ConvertFrom-Json).Images.sqlObserved
    if($env:CF_SQL_IMAGE -cnotmatch '^mcr.microsoft.com/mssql/server@sha256:[a-f0-9]{64}$'){throw 'Reviewed SQL image digest unavailable.'}
    Checked docker @('pull',$env:CF_SQL_IMAGE)
    $env:CF_SQL_IMAGE|Set-Content (Join-Path $run 'sql-image.txt')
    $compose=@('compose','-p',$project,'-f','infra/compose/compose.yml','-f','infra/compose/testing.yml','--profile','distributed')
    Checked docker ($compose+@('--profile','tools','config','--quiet'))
    foreach($service in @('api','web','gateway','inventory','payments','notifications','operator')){Checked docker ($compose+@('--profile','tools','build','--pull',$service))}
    Checked docker ($compose+@('--profile','tools','run','--rm','--no-deps','prepare'))
    Checked docker ($compose+@('up','-d','--wait','--wait-timeout','240','sql'))
    Checked docker ($compose+@('--profile','tools','run','--rm','operator','acceptance-mark'))
    Checked dotnet @('run','--project','tools/CommerceFlow.Deployment','--no-build','--','fixture-settings',$env:CF_STATE)
    $env:CF_TEST_SQL_CONNECTION_FILE=Join-Path $env:CF_STATE 'testing/master-connection'
    # Existing real broker/cache acceptance uses separate generated scopes and loopback ports.
    $env:CF_RABBIT_USER='cf_setup_'+$id;$env:CF_RABBIT_PASSWORD=(New-P8Key).Replace('/','_').Replace('+','-').TrimEnd('=')
    $env:CF_REDIS_PASSWORD=(New-P8Key).Replace('/','_').Replace('+','-').TrimEnd('=')
    if($env:GITHUB_ACTIONS -eq 'true'){Write-Output ('::add-mask::'+$env:CF_RABBIT_PASSWORD);Write-Output ('::add-mask::'+$env:CF_REDIS_PASSWORD)}
    $env:CF_TEST_BROKER_PROJECT='cfphase8-'+$id;$env:CF_TEST_BROKER_CONTAINER=$env:CF_TEST_BROKER_PROJECT+'-rabbitmq-1'
    $env:CF_TEST_REDIS_PROJECT='cfphase9-'+$id;$env:CF_TEST_REDIS_CONTAINER=$env:CF_TEST_REDIS_PROJECT+'-redis-1'
    $env:CF_TEST_PROCESS_ARTIFACTS=Join-Path $run 'worker-logs'
    $env:CF_TEST_RABBIT_SETUP_URI='amqp://'+$env:CF_RABBIT_USER+':'+$env:CF_RABBIT_PASSWORD+'@127.0.0.1:18872/cf_setup'
    $env:CF_TEST_RABBIT_MANAGEMENT_URL='http://127.0.0.1:18873/'
    $env:CF_TEST_REDIS_CONNECTION='127.0.0.1:18879,user=cf_cache,password='+$env:CF_REDIS_PASSWORD+',abortConnect=false,connectTimeout=1000,asyncTimeout=1000,connectRetry=0'
    Checked docker @('compose','-p',$env:CF_TEST_BROKER_PROJECT,'-f','infra/rabbitmq/compose.yml','up','-d','--wait','--wait-timeout','180')
    Checked docker @('compose','-p',$env:CF_TEST_REDIS_PROJECT,'-f','infra/redis/compose.yml','up','-d','--wait','--wait-timeout','90')
    Checked dotnet @('dev-certs','https','--trust')
    foreach($name in @('CommerceFlow.UnitTests','CommerceFlow.IntegrationTests','CommerceFlow.BrokerTests')){
        Checked dotnet @('test',('tests/'+$name),'--no-build','--no-restore','--settings','tests/phase10-sequential.runsettings','--logger',('trx;LogFileName='+$name+'.trx'),'--results-directory',(Join-Path $run 'test-results'))
    }
    $cases=@(Read-P9Cases (Join-Path $run 'test-results'))
    $baseline=Get-Content docs/phase10/baseline-test-identities.json -Raw|ConvertFrom-Json
    Assert-P10AcceptedCases $cases @($baseline.DotNetCases)
    & ./scripts/phase10-browser-acceptance.ps1 -RunDirectory ('artifacts/phase10/linux-browser-'+$id)
    if(-not $?){throw 'Phase 10 browser identity acceptance failed.'}
    # Bound peak memory: stop the fixture graph before starting packaged dependencies.
    Checked docker @('compose','-p',$env:CF_TEST_BROKER_PROJECT,'-f','infra/rabbitmq/compose.yml','stop','--timeout','45')
    Checked docker @('compose','-p',$env:CF_TEST_REDIS_PROJECT,'-f','infra/redis/compose.yml','stop','--timeout','45')
    Checked docker ($compose+@('up','-d','--wait','--wait-timeout','180','rabbitmq','redis'))
    # Packaged profile uses a distinct persistent dataset; migrations are explicit.
    Checked docker ($compose+@('--profile','tools','run','--rm','operator','migrate'))
    Checked docker ($compose+@('--profile','tools','run','--rm','operator','verify'))
    Checked docker ($compose+@('run','--rm','--no-deps','api','--seed=true'))
    Checked docker ($compose+@('up','-d','--wait','--wait-timeout','240','api','web','notifications','inventory','payments'))
    Checked docker ($compose+@('--profile','tools','run','--rm','operator','readiness'))
    Checked docker ($compose+@('up','-d','--wait','--wait-timeout','90','gateway'))
    Checked python @('scripts/phase10-container-checks.py',$project,$env:CF_STATE,$run)
    $ids=& docker @compose ps --quiet;if($LASTEXITCODE -ne 0){throw 'Container listing failed.'}
    & docker stats --no-stream --format '{{json .}}' @ids | Set-Content (Join-Path $run 'resources.jsonl')
    if($LASTEXITCODE -ne 0){throw 'Resource measurement failed.'}
    Checked python @('scripts/phase10-scan-images.py',$project,$run)
    $passed=$true
} finally {
    # Stop only this invocation's exact projects. Ephemeral runner disposal owns
    # eventual volume removal; there is no Docker prune/down -v here.
    $cleanup=$true
    foreach($pair in @(@($project,'infra/compose/compose.yml'),@(('cfphase8-'+$id),'infra/rabbitmq/compose.yml'),@(('cfphase9-'+$id),'infra/redis/compose.yml'))){
        & docker compose -p $pair[0] -f $pair[1] --profile '*' stop --timeout 45
        if($LASTEXITCODE -ne 0){$cleanup=$false}
    }
    @{LinuxAcceptancePassed=($passed -and $cleanup);Phase10Complete=$false;CleanupStoppedOwnedProjects=$cleanup;RunId=$id;BaselineDotNet=411;AddedDotNet=11;BrowserExpected=15;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $run 'summary.json')
    if(-not $cleanup){throw 'Owned container shutdown could not be confirmed.'}
}
