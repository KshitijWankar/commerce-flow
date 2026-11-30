# Shared browser fixture lifecycle; importing this file runs no verification.
function Invoke-CommerceDistributedBrowserFixture {
param([ValidateSet('8','9')][string]$Phase='8',[ValidateSet('5','6','7','8','9','10')][string]$EvidencePhase=$Phase)
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'phase8-fixtures.ps1')
$run=Join-Path $root (('artifacts/phase'+$EvidencePhase+'/distributed-browser-')+[Guid]::NewGuid().ToString('N'))
$id=[Guid]::NewGuid().ToString('N');$processes=@();$owned=@();$broker=$null
$names=@('Commerce__ProcessingProfile','ConnectionStrings__CommerceFlow','ConnectionStrings__Inventory','ConnectionStrings__Payments','Services__inventory__SigningKey','Services__payments__SigningKey','Services__inventory__BaseUrl','Services__payments__BaseUrl','RabbitMQ__ConnectionUri','CommerceFlowAdmin__Email','CommerceFlowAdmin__Password','CommerceApi__BaseUrl','CF_BROWSER_ADMIN_EMAIL','CF_BROWSER_ADMIN_PASSWORD','CF_BROWSER_URL','CF_BROWSER_ARTIFACTS','CF_BROWSER_CHANNEL','Notifications__DeliveryProfile','Jwt__SigningKey','PLAYWRIGHT_BROWSERS_PATH','Messaging__Enabled','Commerce__ReservationLifetime','CF_BROWSER_API_URL','CF_DISTRIBUTED_BROWSER_STAGE')
$previous=@{};foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
Push-Location $root
try {
    New-Item -ItemType Directory -Force $run|Out-Null
    foreach($port in @(18862,18896,18845,18846)){if(Test-P10ListeningPort -Port $port){throw "Distributed fixture port in use: $port"}}
    & dotnet dev-certs https --check --trust
    if($LASTEXITCODE -ne 0){Invoke-P8DotNet -Arguments @('dev-certs','https','--trust')}
    $broker=New-P8BrokerScope
    $env:Commerce__ReservationLifetime='00:02:00';$env:Commerce__ProcessingProfile='Distributed';$env:Messaging__Enabled='true';$env:Notifications__DeliveryProfile='Local'
    $env:Jwt__SigningKey=New-P8Key;$env:Services__inventory__SigningKey=New-P8Key;$env:Services__payments__SigningKey=New-P8Key
    $env:Services__inventory__BaseUrl='https://localhost:18845/';$env:Services__payments__BaseUrl='https://localhost:18846/'
    $env:CommerceApi__BaseUrl='http://127.0.0.1:18862/'
    foreach($entry in @(@{Owner='CommerceFlow';Prefix='CommerceFlowDistributedBrowser_';Project='CommerceFlow.Infrastructure';Host='CommerceFlow.API';Context='CommerceFlowDbContext'},@{Owner='Inventory';Prefix='CommerceFlowInventoryBrowser_';Project='CommerceFlow.Inventory.Infrastructure';Host='CommerceFlow.Inventory.API';Context='InventoryDbContext'},@{Owner='Payments';Prefix='CommerceFlowPaymentsBrowser_';Project='CommerceFlow.Payments.Infrastructure';Host='CommerceFlow.Payments.API';Context='PaymentsDbContext'})) {
        $entry.Database=$entry.Prefix+$id
        $entry.Connection=(New-P10TestConnection $entry.Database)
        [Environment]::SetEnvironmentVariable(('ConnectionStrings__'+$entry.Owner),$entry.Connection)
        $entry.Ef=@('--project',('src/'+$entry.Project),'--startup-project',('src/'+$entry.Host),'--context',$entry.Context)
        $owned+=,$entry
        Invoke-P8DotNet -Arguments (@('ef','database','update','--no-build')+$entry.Ef)
    }
    $env:CommerceFlowAdmin__Email='distributed-admin-'+$id+'@example.test';$env:CommerceFlowAdmin__Password='BrowserOnly!'+(New-P8Key)+'a9'
    $env:RabbitMQ__ConnectionUri=$broker.Uris.ordering
    Invoke-P8DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true','--provision-admin=true')
    $env:RabbitMQ__ConnectionUri=$broker.Uris.inventory
    $processes+=Start-P8Host 'CommerceFlow.Inventory.API' 'https://localhost:18845' (Join-Path $run 'inventory')
    $env:RabbitMQ__ConnectionUri=$broker.Uris.payments
    $processes+=Start-P8Host 'CommerceFlow.Payments.API' 'https://localhost:18846' (Join-Path $run 'payments')
    Wait-P8Http 'https://localhost:18845/health/live';Wait-P8Http 'https://localhost:18846/health/live'
    $env:RabbitMQ__ConnectionUri=$broker.Uris.ordering
    $processes+=Start-P8Host 'CommerceFlow.API' 'http://127.0.0.1:18862' (Join-Path $run 'ordering')
    Wait-P8Http 'http://127.0.0.1:18862/health/live'
    # Wait on the real public projection, not a guessed provisioning delay.
    $ready=$false;$deadline=[DateTimeOffset]::UtcNow.AddSeconds(60)
    while([DateTimeOffset]::UtcNow -lt $deadline){
        try{$product=Invoke-RestMethod 'http://127.0.0.1:18862/api/v1/catalog/products/20000000-0000-0000-0000-000000000001';if(@($product.variants|Where-Object {$_.id -eq '30000000-0000-0000-0000-000000000001' -and $_.available -eq 20}).Count -eq 1){$ready=$true;break}}catch{}
        Start-Sleep -Milliseconds 200
    }
    if(-not $ready){throw 'Authoritative provisioning was not projected before the bounded deadline.'}
    $processes+=Start-P8Host 'CommerceFlow.Web' 'https://localhost:18896' (Join-Path $run 'web')
    Wait-P8Http 'https://localhost:18896/Account/Login'
    $env:CF_BROWSER_API_URL='http://127.0.0.1:18862/'
    $env:CF_BROWSER_URL='https://localhost:18896';$env:CF_BROWSER_ARTIFACTS=$run;$env:CF_BROWSER_ADMIN_EMAIL=$env:CommerceFlowAdmin__Email;$env:CF_BROWSER_ADMIN_PASSWORD=$env:CommerceFlowAdmin__Password
    $env:PLAYWRIGHT_BROWSERS_PATH=Join-Path $root '.local/playwright'
    $edge=if($env:OS -eq 'Windows_NT'){Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft/Edge/Application/msedge.exe'}else{'/nonexistent-commerceflow-edge'}
    if(Test-Path $edge){$env:CF_BROWSER_CHANNEL='msedge'}else{$env:CF_BROWSER_CHANNEL=''}
    foreach($contract in @('order-phase-polling','order-access-denial')){
        $result=& node --test --test-reporter=tap ("tests/CommerceFlow.BrowserTests/$contract.test.mjs")
        $contractExit=$LASTEXITCODE;$result|Set-Content (Join-Path $run ($contract+'.tap')) -Encoding UTF8
        if($contractExit -ne 0){throw "Distributed browser contract regressions failed: $contract"}
    }
    $probe=& dotnet run --project tools/CommerceFlow.BrokerSetup --no-build --no-launch-profile -- --probe-participants
    $probeExit=$LASTEXITCODE;$probe|Set-Content (Join-Path $run 'startup-preflight.json') -Encoding UTF8
    if($probeExit -ne 0){throw 'Owned SQL/RabbitMQ readiness or protected endpoint probe failed; browser workflows were not started.'}
    foreach($stage in @('Representative','Remaining')){
        $env:CF_DISTRIBUTED_BROWSER_STAGE=$stage
        $tap=& node --test --test-concurrency=1 --test-reporter=tap tests/CommerceFlow.BrowserTests/distributed-commerce.test.mjs
        $code=$LASTEXITCODE;$tap|Set-Content (Join-Path $run ('distributed-browser-'+$stage.ToLowerInvariant()+'.tap')) -Encoding UTF8;$tap|Write-Output
        if($code -ne 0){throw "Distributed browser $stage stage failed; inspect $run. Later stages were not run."}
        $stageReport=Get-Content (Join-Path $run ('distributed-browser-'+$stage.ToLowerInvariant()+'.json')) -Raw|ConvertFrom-Json
        $expected=if($stage -eq 'Representative'){1}else{4}
        if($stageReport.Passed -ne $true -or @($stageReport.Cases).Count -ne $expected){throw 'Incomplete focused browser evidence.'}
    }
    $representative=Get-Content (Join-Path $run 'distributed-browser-representative.json') -Raw|ConvertFrom-Json
    $remaining=Get-Content (Join-Path $run 'distributed-browser-remaining.json') -Raw|ConvertFrom-Json
    $cases=@($representative.Cases)+@($remaining.Cases)
    if(@($cases|Select-Object -Unique).Count -ne 5){throw 'Every original distributed browser identity must pass exactly once.'}
    @{Passed=$true;Cases=$cases;RepresentativePassedFirst=$true;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $run 'distributed-browser-verification.json') -Encoding UTF8
    $evidence=Get-Content (Join-Path $run 'distributed-browser-verification.json') -Raw|ConvertFrom-Json
    if($evidence.Passed -ne $true -or @($evidence.Cases).Count -ne 5){throw 'Distributed browser evidence incomplete.'}
    @{Passed=$true;ReportDirectory=$run;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $root ('artifacts/phase'+$EvidencePhase+'/distributed-browser-latest.json')) -Encoding UTF8
}finally {
    foreach($process in $processes){if(-not $process.HasExited){Stop-Process -Id $process.Id;$process.WaitForExit(5000)|Out-Null}}
    try{
        foreach($entry in $owned){
            if($entry.Database -cne ($entry.Prefix+$id) -or $entry.Database -notmatch '^CommerceFlow(Distributed|Inventory|Payments)Browser_[a-f0-9]{32}$'){throw 'Unsafe database fixture cleanup.'}
            if([Environment]::GetEnvironmentVariable('ConnectionStrings__'+$entry.Owner) -cne $entry.Connection){throw 'Cleanup connection changed.'}
            Assert-P10FixtureServer
        Invoke-P8DotNet -Arguments (@('ef','database','drop','--force','--no-build')+$entry.Ef)
        }
    }finally{try{Remove-P8BrokerScope $broker}finally{foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])};Pop-Location}}
}

}
