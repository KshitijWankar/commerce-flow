# Focused distributed-browser diagnosis, not full Phase 8 acceptance.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'phase8-fixtures.ps1')
. (Join-Path $PSScriptRoot 'phase8-cleanup.ps1')
$id=[Guid]::NewGuid().ToString('N');$project='cfphase8-'+$id
$run=Join-Path $root ('artifacts/phase8/focused-browser-'+$id);$started=$false;$stage='Preflight'
$names=@('DOTNET_CLI_HOME','NUGET_PACKAGES','CF_RABBIT_IMAGE','CF_RABBIT_USER','CF_RABBIT_PASSWORD','CF_TEST_RABBIT_SETUP_URI','CF_TEST_RABBIT_MANAGEMENT_URL','CF_TEST_BROKER_PROJECT','CF_TEST_BROKER_CONTAINER','PLAYWRIGHT_BROWSERS_PATH','CF_BROWSER_CHANNEL')
$previous=@{};foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
Push-Location $root
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    $engine=Invoke-P8DockerCleanupCommand -Arguments @('info','--format','{{.OSType}}')
    $engine.Output|Set-Content (Join-Path $run 'docker-preflight.log') -Encoding UTF8
    if($engine.ExitCode -ne 0 -or $engine.Output.Trim() -ne 'linux'){throw 'Focused real-service verification requires access to a running Docker Linux-container engine.'}
    $env:DOTNET_CLI_HOME=Join-Path $root '.local';$env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $stage='Focused host/tool builds'
    foreach($target in @('CommerceFlow.API','CommerceFlow.Web','CommerceFlow.Inventory.API','CommerceFlow.Payments.API')){Invoke-P8DotNet -Arguments @('build',('src/'+$target),'--no-restore','-v:q')}
    Invoke-P8DotNet -Arguments @('build','tools/CommerceFlow.BrokerSetup','--no-restore','-v:q')
    if(-not(Test-Path tests/CommerceFlow.BrowserTests/node_modules/playwright-core)){
        & npm.cmd ci --prefix tests/CommerceFlow.BrowserTests --cache .local/npm --ignore-scripts --include=dev --no-fund
        if($LASTEXITCODE -ne 0){throw 'Browser dependency restore failed.'}
    }
    $env:PLAYWRIGHT_BROWSERS_PATH=Join-Path $root '.local/playwright'
    $edge=Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft/Edge/Application/msedge.exe'
    if(Test-Path $edge){$env:CF_BROWSER_CHANNEL='msedge'}else{
        $env:CF_BROWSER_CHANNEL=''; & node tests/CommerceFlow.BrowserTests/node_modules/playwright-core/cli.js install chromium --only-shell
        if($LASTEXITCODE -ne 0){throw 'Chromium unavailable.'}
    }
    $stage='Native selector regression'
    $selector=& node --test --test-reporter=tap tests/CommerceFlow.BrowserTests/variant-selection.test.mjs
    $selectorExit=$LASTEXITCODE;$selector|Set-Content (Join-Path $run 'selector-regression.tap') -Encoding UTF8;$selector|Write-Output
    if($selectorExit -ne 0){throw 'Real-browser native selection regression failed.'}
    $env:CF_RABBIT_USER='cf_setup_'+$id;$env:CF_RABBIT_PASSWORD=(New-P8Key).Replace('/','_').Replace('+','-').TrimEnd('=')
    $stage='Owned broker startup'
    Remove-P8FailedBrokerFixtures -Root $root -CurrentRunId $id
    foreach($port in @(18872,18873)){if(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue){throw "Fixture broker port in use: $port"}}
    $image=Invoke-P8DockerCleanupCommand -Arguments @('image','inspect','rabbitmq:4.3.7-management','--format','{{json .RepoDigests}}')
    if($image.ExitCode -ne 0){& docker pull rabbitmq:4.3.7-management;if($LASTEXITCODE -ne 0){throw 'Broker image unavailable.'};$image=Invoke-P8DockerCleanupCommand -Arguments @('image','inspect','rabbitmq:4.3.7-management','--format','{{json .RepoDigests}}')}
    if($image.ExitCode -ne 0){throw 'Broker image digest unavailable.'}
    $digest=@(($image.Output|ConvertFrom-Json)|Where-Object {$_ -match '^rabbitmq@sha256:[a-f0-9]{64}$'})|Select-Object -First 1
    if(-not $digest){throw 'Official broker digest required.'};$env:CF_RABBIT_IMAGE=$digest
    $compose=@('compose','-p',$project,'-f',(Join-Path $root 'infra/rabbitmq/compose.yml'))
    $started=$true;& docker @compose up -d --wait --wait-timeout 180
    if($LASTEXITCODE -ne 0){throw 'Broker fixture startup failed.'}
    $env:CF_TEST_RABBIT_SETUP_URI='amqp://'+$env:CF_RABBIT_USER+':'+$env:CF_RABBIT_PASSWORD+'@127.0.0.1:18872/cf_setup'
    $env:CF_TEST_RABBIT_MANAGEMENT_URL='http://127.0.0.1:18873/';$env:CF_TEST_BROKER_PROJECT=$project;$env:CF_TEST_BROKER_CONTAINER=$project+'-rabbitmq-1'
    $stage='Protected startup probes, representative checkout, remaining journeys'
    $since=[DateTimeOffset]::UtcNow
    & ./scripts/verify-distributed-browser.ps1
    if(-not $?){throw 'Focused distributed workflows failed.'}
    $browser=Get-Content artifacts/phase8/distributed-browser-latest.json -Raw|ConvertFrom-Json
    if($browser.Passed -ne $true -or [DateTimeOffset]::Parse($browser.CompletedAtUtc) -lt $since){throw 'Fresh focused browser evidence required.'}
    $cleanup=Remove-P8OwnedBroker -Root $root -Project $project -RunId $id -ReportDirectory $run;$started=$false
    if(-not $cleanup.Passed){throw 'Owned focused broker cleanup failed.'}
    @{Passed=$true;Phase8Complete=$false;ReportDirectory=$run;BrowserReports=$browser.ReportDirectory;RepresentativePassedFirst=$true;DistributedJourneysPassed=5;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
    Write-Output 'Focused distributed startup, checkout and five browser journeys passed. Full Phase 8 acceptance is separate.'
}catch{
    $original=$_
    try{@{Passed=$false;Phase8Complete=$false;Stage=$stage;Reason=$original.Exception.Message;ScriptStack=$original.ScriptStackTrace}|ConvertTo-Json|Set-Content (Join-Path $run 'failed-attempt.json') -Encoding UTF8}catch{}
    throw $original
}finally{
    try{if($started){$cleanup=Remove-P8OwnedBroker -Root $root -Project $project -RunId $id -ReportDirectory $run;if(-not $cleanup.Passed){Write-Warning 'Focused owned broker cleanup failed; see cleanup.json.'}}}
    finally{foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])};Pop-Location}
}
