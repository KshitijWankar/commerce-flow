#requires -Version 5.1
[CmdletBinding()]
param([ValidateSet('DotNet','Browser','All')][string]$Stage='All',[string]$ResumeRun)
$ErrorActionPreference='Stop'
if($env:NODE_TLS_REJECT_UNAUTHORIZED -eq '0'){throw 'Global Node TLS validation bypass is not allowed.'}
if($env:OS -ne 'Windows_NT' -or $env:CF_TEST_SQL_CONNECTION_FILE){throw 'Windows acceptance requires the native Windows/LocalDB backend.'}
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
. (Join-Path $PSScriptRoot 'phase9-test-evidence.ps1')
. (Join-Path $PSScriptRoot 'phase10-test-evidence.ps1')
$id=[Guid]::NewGuid().ToString('N')
$run=Join-Path $root ('artifacts/phase10/windows-acceptance-'+$id)
$brokerProject='cfphase8-'+$id;$redisProject='cfphase9-'+$id
$brokerStarted=$false;$redisStarted=$false;$cleanup=$true;$dotnetPassed=$false;$browserPassed=$false;$passed=$false;$dotnetReused=$false
$names=@('DOTNET_CLI_HOME','NUGET_PACKAGES','MSBUILDDISABLENODEREUSE','DOTNET_CLI_USE_MSBUILD_SERVER','UseSharedCompilation','Commerce__ProcessingProfile','Messaging__Enabled','Jwt__SigningKey','Notifications__SigningKey','Notifications__DeliveryProfile','Cache__Mode','Notifications__CommerceEnabled','Observability__Enabled','Resilience__ReadPoliciesEnabled','CF_RABBIT_IMAGE','CF_RABBIT_USER','CF_RABBIT_PASSWORD','CF_REDIS_IMAGE','CF_REDIS_PASSWORD','CF_TEST_RABBIT_SETUP_URI','CF_TEST_RABBIT_MANAGEMENT_URL','CF_TEST_BROKER_PROJECT','CF_TEST_BROKER_CONTAINER','CF_TEST_PROCESS_ARTIFACTS','CF_TEST_REDIS_CONNECTION','CF_TEST_REDIS_PROJECT','CF_TEST_REDIS_CONTAINER')
$saved=@{};foreach($name in $names){$saved[$name]=[Environment]::GetEnvironmentVariable($name)}
function Key { $bytes=New-Object byte[] 32;$rng=[Security.Cryptography.RandomNumberGenerator]::Create();try{$rng.GetBytes($bytes);[Convert]::ToBase64String($bytes)}finally{$rng.Dispose()} }
function Checked([string]$Exe,[string[]]$Arguments){& $Exe @Arguments;if($LASTEXITCODE -ne 0){throw ($Exe+' stage failed with exit '+$LASTEXITCODE)}}
function Headroom([long]$Minimum){
    $memory=Get-CimInstance Win32_OperatingSystem;$available=[long]$memory.FreePhysicalMemory*1024
    @{AvailableBytes=$available;RequiredAvailableBytes=$Minimum;AtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json -Compress|Add-Content (Join-Path $run 'host-memory.jsonl') -Encoding UTF8
    if($available -lt $Minimum){throw 'Insufficient free host RAM for this sequential Phase 10 stage. No shared SQL/VM setting or unrelated process was changed.'}
}
function StopOwned([string]$Project,[string]$Service,[string]$Compose){
    $name=$Project+'-'+$Service+'-1'
    $labels=& docker inspect --format '{{json .Config.Labels}}' $name
    if($LASTEXITCODE -ne 0){throw 'Owned fixture inspection failed.'}
    $labels=$labels|ConvertFrom-Json
    if($labels.'com.docker.compose.project' -cne $Project -or $labels.'com.docker.compose.service' -cne $Service){throw 'Fixture ownership mismatch.'}
    Checked docker @('compose','-p',$Project,'-f',$Compose,'stop','--timeout','45',$Service)
    $state=& docker inspect --format '{{json .State}}' $name
    if($LASTEXITCODE -ne 0 -or ($state|ConvertFrom-Json).Running){throw 'Owned fixture shutdown not confirmed.'}
}
Push-Location $root
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    Headroom $(if($Stage -eq 'DotNet'){1GB}else{2GB})
    foreach($port in @(18872,18873,18879)){if(Test-P10ListeningPort $port){throw 'A required fixture port is occupied; refusing takeover.'}}
    $env:DOTNET_CLI_HOME=Join-Path $root '.local';$env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_USE_MSBUILD_SERVER='0';$env:UseSharedCompilation='false'
    $env:Commerce__ProcessingProfile='Atomic';$env:Messaging__Enabled='true';$env:Notifications__DeliveryProfile='Local'
    $env:Cache__Mode='Disabled';$env:Notifications__CommerceEnabled='false';$env:Observability__Enabled='false';$env:Resilience__ReadPoliciesEnabled='false'
    $env:Jwt__SigningKey=Key;$env:Notifications__SigningKey=Key
    $pins=(Get-Content infra/compose/images.json -Raw|ConvertFrom-Json).Images
    $env:CF_RABBIT_IMAGE=$pins.rabbitmq;$env:CF_REDIS_IMAGE=$pins.redis
    # Inspect pinned images locally; no pulls or rebuilds are necessary here.
    foreach($image in @($env:CF_RABBIT_IMAGE,$env:CF_REDIS_IMAGE)){Checked docker @('image','inspect','--format','{{.Id}}',$image)}
    $env:CF_RABBIT_USER='cf_setup_'+$id;$env:CF_RABBIT_PASSWORD=(Key).Replace('/','_').Replace('+','-').TrimEnd('=');$env:CF_REDIS_PASSWORD=(Key).Replace('/','_').Replace('+','-').TrimEnd('=')
    $env:CF_TEST_RABBIT_SETUP_URI='amqp://'+$env:CF_RABBIT_USER+':'+$env:CF_RABBIT_PASSWORD+'@127.0.0.1:18872/cf_setup'
    $env:CF_TEST_RABBIT_MANAGEMENT_URL='http://127.0.0.1:18873/';$env:CF_TEST_BROKER_PROJECT=$brokerProject;$env:CF_TEST_BROKER_CONTAINER=$brokerProject+'-rabbitmq-1'
    $env:CF_TEST_REDIS_CONNECTION='127.0.0.1:18879,user=cf_cache,password='+$env:CF_REDIS_PASSWORD+',abortConnect=false,connectTimeout=1000,asyncTimeout=1000,connectRetry=0'
    $env:CF_TEST_REDIS_PROJECT=$redisProject;$env:CF_TEST_REDIS_CONTAINER=$redisProject+'-redis-1';$env:CF_TEST_PROCESS_ARTIFACTS=Join-Path $run 'worker-logs'
    $testDirectory=Join-Path $run 'test-results'
    if($Stage -eq 'All' -and (Test-Path artifacts/phase10/windows-dotnet-latest.json)){
        $checkpoint=Get-Content artifacts/phase10/windows-dotnet-latest.json -Raw|ConvertFrom-Json
        & python scripts/phase10-checkpoint.py check $checkpoint.ReportDirectory
        if($LASTEXITCODE -eq 0){
            $dotnetPassed=$true;$dotnetReused=$true
            $checkpoint|ConvertTo-Json|Set-Content (Join-Path $run 'dotnet-reuse.json') -Encoding UTF8
        }
    }
    if($Stage -ne 'Browser' -and -not $dotnetReused){
        if($ResumeRun){
            $previousRun=[IO.Path]::GetFullPath((Join-Path $root $ResumeRun))
            if(-not $previousRun.StartsWith((Join-Path $root 'artifacts/phase10/windows-acceptance-'),[StringComparison]::OrdinalIgnoreCase) -or (Split-Path $previousRun -Leaf) -cnotmatch '^windows-acceptance-[a-f0-9]{32}$'){throw 'Unsafe resume evidence directory.'}
            New-Item -ItemType Directory -Force $testDirectory|Out-Null
            foreach($assembly in @('unit','integration')){
                Checked python @('scripts/phase10-stage-inputs.py','check',$previousRun,$assembly)
                Copy-Item -LiteralPath (Join-Path $previousRun ('test-results/'+$assembly+'.trx')) -Destination (Join-Path $testDirectory ($assembly+'.trx'))
                Copy-Item -LiteralPath (Join-Path $previousRun ($assembly+'-inputs.json')) -Destination (Join-Path $run ($assembly+'-reused-inputs.json'))
            }
            @{SourceRun=$previousRun;Stages=@('unit','integration');InputHashesMatched=$true}|ConvertTo-Json|Set-Content (Join-Path $run 'reused-stages.json') -Encoding UTF8
        }else{
            Checked dotnet @('test','tests/CommerceFlow.UnitTests','--no-build','--no-restore','--settings','tests/phase10-sequential.runsettings','--logger','trx;LogFileName=unit.trx','--results-directory',$testDirectory)
            $redisStarted=$true
            Checked docker @('compose','-p',$redisProject,'-f','infra/redis/compose.yml','up','-d','--wait','--wait-timeout','90')
            Headroom 1GB
            Checked dotnet @('test','tests/CommerceFlow.IntegrationTests','--no-build','--no-restore','--settings','tests/phase10-sequential.runsettings','--logger','trx;LogFileName=integration.trx','--results-directory',$testDirectory)
            StopOwned $redisProject redis infra/redis/compose.yml
        }
        $brokerStarted=$true
        Checked docker @('compose','-p',$brokerProject,'-f','infra/rabbitmq/compose.yml','up','-d','--wait','--wait-timeout','180')
        Headroom 1GB
        Checked dotnet @('test','tests/CommerceFlow.BrokerTests','--no-build','--no-restore','--settings','tests/phase10-sequential.runsettings','--logger','trx;LogFileName=broker.trx','--results-directory',$testDirectory)
        $baseline=Get-Content docs/phase10/baseline-test-identities.json -Raw|ConvertFrom-Json
        Assert-P10AcceptedCases @(Read-P9Cases $testDirectory) @($baseline.DotNetCases)
        $dotnetPassed=$true
    }
    if($Stage -ne 'DotNet'){
        Headroom 2GB
        $redisStarted=$true;$brokerStarted=$true
        Checked docker @('compose','-p',$redisProject,'-f','infra/redis/compose.yml','up','-d','--wait','--wait-timeout','90')
        Checked docker @('compose','-p',$brokerProject,'-f','infra/rabbitmq/compose.yml','up','-d','--wait','--wait-timeout','180')
        & ./scripts/phase10-browser-acceptance.ps1 -RunDirectory ('artifacts/phase10/windows-browser-'+$id)
        if(-not $?){throw 'Phase 10 browser acceptance failed.'}
        $browserPassed=$true
    }
    $passed=$true
}finally{
    try{
    if($redisStarted){try{StopOwned $redisProject redis infra/redis/compose.yml}catch{$cleanup=$false;Write-Warning 'Owned Redis shutdown requires review.'}}
    if($brokerStarted){try{StopOwned $brokerProject rabbitmq infra/rabbitmq/compose.yml}catch{$cleanup=$false;Write-Warning 'Owned RabbitMQ shutdown requires review.'}}
    $record=@{Passed=($passed -and $cleanup);Phase10Complete=$false;Stage=$Stage;DotNetPassed=$dotnetPassed;DotNetReused=$dotnetReused;BrowserPassed=$browserPassed;CleanupStoppedOwnedProjects=$cleanup;PreservedDockerVolumes=$true;BrokerProject=$brokerProject;RedisProject=$redisProject;ReportDirectory=$run;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}
    $record|ConvertTo-Json|Set-Content (Join-Path $run 'summary.json') -Encoding UTF8
    if($dotnetPassed -and $cleanup -and -not $dotnetReused){
        & python scripts/phase10-checkpoint.py seal $run
        if($LASTEXITCODE -ne 0){throw 'Completed results could not be sealed; do not reuse this checkpoint.'}
    }
    if(-not $cleanup){throw 'Owned fixture shutdown failed; acceptance remains incomplete.'}
    }finally{
        foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$saved[$name])}
        Pop-Location
        Write-Output ('Phase 10 Windows evidence: '+$run)
    }
}
