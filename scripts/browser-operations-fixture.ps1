# Shared browser fixture lifecycle; importing this file runs no verification.
function Invoke-CommerceOperationsBrowserFixture {
param([ValidateSet('9','10')][string]$EvidencePhase='9')
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'phase8-fixtures.ps1')
. (Join-Path $PSScriptRoot 'phase9-fixtures.ps1')
. (Join-Path $PSScriptRoot 'phase9-node-process.ps1')
$id=[Guid]::NewGuid().ToString('N');$run=Join-Path $root (('artifacts/phase'+$EvidencePhase+'/feature-browser-')+$id)
$processes=@();$owned=@();$broker=$null;$node=$null;$notice=$null;$primaryFailure=$null;$featureReport=$null
$names=@('ConnectionStrings__CommerceFlow','ConnectionStrings__Inventory','ConnectionStrings__Payments','ConnectionStrings__Notifications','Jwt__SigningKey','Services__inventory__SigningKey','Services__payments__SigningKey','Services__inventory__BaseUrl','Services__payments__BaseUrl','Notifications__SigningKey','Notifications__BaseUrl','Notifications__CommerceEnabled','RabbitMQ__ConnectionUri','Commerce__ProcessingProfile','CommerceFlowAdmin__Email','CommerceFlowAdmin__Password','CF_BROWSER_ADMIN_EMAIL','CF_BROWSER_ADMIN_PASSWORD','CF_BROWSER_ARTIFACTS','CF_BROWSER_CHANNEL','CF_P9_BROWSER_URL','CF_P9_CONTROL_NONCE','CF_P9_TRACE_ID','CF_P9_CANARY','PLAYWRIGHT_BROWSERS_PATH')
$previous=@{};foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
Push-Location $root
try{
    New-Item -ItemType Directory -Force $run|Out-Null
    foreach($port in @(18863,18896,18845,18846,18847,18897,18898)){if(Test-P10ListeningPort -Port $port){throw "Feature fixture port already in use: $port"}}
    if(-not $env:CF_TEST_REDIS_CONNECTION){throw 'Use verify-phase9.ps1 to provision the isolated real Redis fixture.'}
    $broker=New-P8BrokerScope
    $jwt=New-P8Key;$delivery=New-P8Key;$hint=New-P8Key;$inventoryKey=New-P8Key;$paymentsKey=New-P8Key;$probeKey=(New-P8Key).Replace('/','_').Replace('+','-').TrimEnd('=')
    $canary='phase9-private-canary-'+[Guid]::NewGuid().ToString('N');$trace=[Guid]::NewGuid().ToString('N');$nonce=[Guid]::NewGuid().ToString('N')
    $common=@{Observability__Enabled='true';Observability__OtlpEndpoint='http://127.0.0.1:18898/';Observability__OtlpHeaders=('x-cf-probe-key='+$probeKey);OTEL_METRIC_EXPORT_INTERVAL='2000'}
    function Settings([hashtable]$Values){$result=@{};foreach($name in $common.Keys){$result[$name]=$common[$name]};foreach($name in $Values.Keys){$result[$name]=$Values[$name]};return $result}
    $env:Commerce__ProcessingProfile='Distributed';$env:Jwt__SigningKey=$jwt;$env:Notifications__SigningKey=$delivery;$env:Notifications__CommerceEnabled='false'
    $env:Services__inventory__SigningKey=$inventoryKey;$env:Services__payments__SigningKey=$paymentsKey
    $env:Services__inventory__BaseUrl='https://localhost:18845/';$env:Services__payments__BaseUrl='https://localhost:18846/'
    $env:Notifications__BaseUrl='https://localhost:18847/';$env:RabbitMQ__ConnectionUri=$broker.Uris.ordering
    foreach($entry in @(
        @{Owner='CommerceFlow';Prefix='CommerceFlowDistributedBrowser_';Project='CommerceFlow.Infrastructure';Host='CommerceFlow.API';Context='CommerceFlowDbContext'},
        @{Owner='Inventory';Prefix='CommerceFlowInventoryBrowser_';Project='CommerceFlow.Inventory.Infrastructure';Host='CommerceFlow.Inventory.API';Context='InventoryDbContext'},
        @{Owner='Payments';Prefix='CommerceFlowPaymentsBrowser_';Project='CommerceFlow.Payments.Infrastructure';Host='CommerceFlow.Payments.API';Context='PaymentsDbContext'},
        @{Owner='Notifications';Prefix='CommerceFlowNotificationsBrowser_';Project='CommerceFlow.Notifications.Infrastructure';Host='CommerceFlow.Notifications.Worker';Context='NotificationDbContext'})){
        $entry.Database=$entry.Prefix+$id;$entry.Connection=(New-P10TestConnection $entry.Database)
        [Environment]::SetEnvironmentVariable(('ConnectionStrings__'+$entry.Owner),$entry.Connection)
        $entry.Ef=@('--project',('src/'+$entry.Project),'--startup-project',('src/'+$entry.Host),'--context',$entry.Context);$owned+=,$entry
        Invoke-P8DotNet -Arguments (@('ef','database','update','--no-build')+$entry.Ef)
    }
    $coreConnection=$owned[0].Connection;$inventoryConnection=$owned[1].Connection;$paymentConnection=$owned[2].Connection;$noticeConnection=$owned[3].Connection
    $env:CommerceFlowAdmin__Email='phase9-admin-'+$id+'@example.test';$env:CommerceFlowAdmin__Password='FixtureOnly!'+(New-P8Key)+'a9'
    Invoke-P8DotNet -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true','--provision-admin=true')
    $probe=Start-P9Host 'CommerceFlow.TelemetryProbe' 'http://127.0.0.1:18898' (Join-Path $run 'otlp') @{CF_OTLP_PROBE_KEY=$probeKey;CF_OTLP_PROBE_CANARY=$canary} $root;$processes+=,$probe
    $probeHeaders=@{'x-cf-probe-key'=$probeKey}
    $deadline=[DateTimeOffset]::UtcNow.AddSeconds(30);$ready=$false
    while([DateTimeOffset]::UtcNow -lt $deadline){try{$health=Invoke-RestMethod 'http://127.0.0.1:18898/health/live' -Headers $probeHeaders;if($health.status -eq 'live'){$ready=$true;break}}catch{};Start-Sleep -Milliseconds 200}
    if(-not $ready){throw 'OTLP fixture failed authenticated startup readiness.'}
    $noticeSettings=Settings @{ConnectionStrings__Notifications=$noticeConnection;Notifications__SigningKey=$delivery;Notifications__CommerceEnabled='true';Notifications__EnableWorker='false';Notifications__HintBaseUrl='https://localhost:18896/';Notifications__HintSigningKey=$hint;Notifications__CommerceOutboxDirectory=(Join-Path $run 'private-commerce-mail')}
    $notice=Start-P9Host 'CommerceFlow.Notifications.Worker' 'https://localhost:18847' (Join-Path $run 'notifications') $noticeSettings $root;$processes+=,$notice
    $processes+=Start-P9Host 'CommerceFlow.Inventory.API' 'https://localhost:18845' (Join-Path $run 'inventory') (Settings @{ConnectionStrings__Inventory=$inventoryConnection;Services__inventory__SigningKey=$inventoryKey;RabbitMQ__ConnectionUri=$broker.Uris.inventory;Notifications__CommerceEnabled='true'}) $root
    $processes+=Start-P9Host 'CommerceFlow.Payments.API' 'https://localhost:18846' (Join-Path $run 'payments') (Settings @{ConnectionStrings__Payments=$paymentConnection;Services__payments__SigningKey=$paymentsKey;RabbitMQ__ConnectionUri=$broker.Uris.payments}) $root
    Wait-P8Http 'https://localhost:18845/health/live';Wait-P8Http 'https://localhost:18846/health/live';Wait-P8Http 'https://localhost:18847/health/live'
    $forward=@{GatewayForwarding__Enabled='true';GatewayForwarding__KnownProxy='127.0.0.1;::1';GatewayForwarding__AllowedHosts='localhost'}
    $coreSettings=Settings (@{ConnectionStrings__CommerceFlow=$coreConnection;Commerce__ProcessingProfile='Distributed';Commerce__ReservationLifetime='00:02:00';Jwt__SigningKey=$jwt;Services__inventory__SigningKey=$inventoryKey;Services__payments__SigningKey=$paymentsKey;Services__inventory__BaseUrl='https://localhost:18845/';Services__payments__BaseUrl='https://localhost:18846/';RabbitMQ__ConnectionUri=$broker.Uris.ordering;Notifications__CommerceEnabled='true';Notifications__SigningKey=$delivery;Notifications__BaseUrl='https://localhost:18847/';Cache__Mode='Redis';Cache__KeyNamespace=('phase9-'+$id);ConnectionStrings__Redis=$env:CF_TEST_REDIS_CONNECTION;Resilience__ReadPoliciesEnabled='true'}+$forward)
    $processes+=Start-P9Host 'CommerceFlow.API' 'https://localhost:18863' (Join-Path $run 'ordering') $coreSettings $root
    Wait-P8Http 'https://localhost:18863/health/live'
    $deadline=[DateTimeOffset]::UtcNow.AddSeconds(60);$ready=$false
    while([DateTimeOffset]::UtcNow -lt $deadline){try{$product=Invoke-RestMethod 'https://localhost:18863/api/v1/catalog/products/20000000-0000-0000-0000-000000000001';if(@($product.variants|Where-Object {$_.id -eq '30000000-0000-0000-0000-000000000001' -and $_.available -eq 20}).Count -eq 1){$ready=$true;break}}catch{};Start-Sleep -Milliseconds 200}
    if(-not $ready){throw 'Owned stock projection did not become ready.'}
    $processes+=Start-P9Host 'CommerceFlow.Web' 'https://localhost:18896' (Join-Path $run 'web') (Settings (@{Commerce__ProcessingProfile='Distributed';CommerceApi__BaseUrl='https://localhost:18863/';Notifications__CommerceEnabled='true';Notifications__HintSigningKey=$hint}+$forward)) $root
    Wait-P8Http 'https://localhost:18896/Account/Login'
    $processes+=Start-P9Host 'CommerceFlow.Gateway' 'https://localhost:18897' (Join-Path $run 'gateway') (Settings @{Gateway__WebBaseUrl='https://localhost:18896/';Gateway__ApiBaseUrl='https://localhost:18863/';Gateway__PublicHosts='localhost';Jwt__SigningKey=$jwt;Jwt__Issuer='CommerceFlow.Distributed';Jwt__Audience='CommerceFlow.Distributed.ApiClients'}) $root
    Wait-P8Http 'https://localhost:18897/health/live'
    $env:CF_P9_BROWSER_URL='https://localhost:18897';$env:CF_BROWSER_ARTIFACTS=$run;$env:CF_P9_CONTROL_NONCE=$nonce;$env:CF_P9_TRACE_ID=$trace;$env:CF_P9_CANARY=$canary
    $env:CF_BROWSER_ADMIN_EMAIL=$env:CommerceFlowAdmin__Email;$env:CF_BROWSER_ADMIN_PASSWORD=$env:CommerceFlowAdmin__Password
    $env:PLAYWRIGHT_BROWSERS_PATH=Join-Path $root '.local/playwright';$edge=if($env:OS -eq 'Windows_NT'){Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft/Edge/Application/msedge.exe'}else{'/nonexistent-commerceflow-edge'};$env:CF_BROWSER_CHANNEL=if(Test-Path $edge){'msedge'}else{''}
    $node=Start-P9NodeTestProcess -Root $root -ReportDirectory $run -Arguments @('--test','--test-concurrency=1','--test-reporter=tap','tests/CommerceFlow.BrowserTests/phase9-commerce.test.mjs')
    $restarts=@();$telemetryRestarts=@();$handled=@{};$end=[DateTimeOffset]::UtcNow.AddMinutes(10)
    while(-not $node.HasExited){
        if([DateTimeOffset]::UtcNow -gt $end){throw 'Feature browser exceeded its bounded fixture deadline.'}
        $requestPath=Join-Path $run 'control.request.json'
        if(Test-Path -LiteralPath $requestPath){
            $request=Get-Content -LiteralPath $requestPath -Raw|ConvertFrom-Json
            if($request.Nonce -cne $nonce -or $request.Id -notmatch '^[a-f0-9-]{36}$'){throw 'Invalid private fixture control identity.'}
            if(-not $handled.ContainsKey($request.Id)){
                if($request.Action -eq 'stop-notifications'){
                    if($notice.HasExited){throw 'Owned notification process already exited unexpectedly.'}
                    $pidBefore=$notice.Id;$notice.Kill();$notice.WaitForExit(5000)|Out-Null
                    $ack=@{Id=$request.Id;Passed=$true;ProcessId=$pidBefore}
                }elseif($request.Action -eq 'start-notifications'){
                    if(-not $notice.HasExited){throw 'Refusing duplicate notification host startup.'}
                    $notice=Start-P9Host 'CommerceFlow.Notifications.Worker' 'https://localhost:18847' (Join-Path $run ('notifications-restart-'+[Guid]::NewGuid().ToString('N'))) $noticeSettings $root;$processes+=,$notice
                    Wait-P8Http 'https://localhost:18847/health/live';if($notice.Id -eq $pidBefore){throw 'Actual notification process restart not proven.'}
                    $restarts+=@{OldProcessId=$pidBefore;NewProcessId=$notice.Id};$ack=@{Id=$request.Id;Passed=$true;ProcessId=$notice.Id}
                }elseif($request.Action -eq 'stop-telemetry'){
                    if($probe.HasExited){throw 'Owned telemetry probe already exited unexpectedly.'}
                    $probeBefore=$probe.Id;$probe.Kill();$probe.WaitForExit(5000)|Out-Null;$ack=@{Id=$request.Id;Passed=$true;ProcessId=$probeBefore}
                }elseif($request.Action -eq 'start-telemetry'){
                    if(-not $probe.HasExited){throw 'Refusing duplicate telemetry probe startup.'}
                    $probe=Start-P9Host 'CommerceFlow.TelemetryProbe' 'http://127.0.0.1:18898' (Join-Path $run ('otlp-restart-'+[Guid]::NewGuid().ToString('N'))) @{CF_OTLP_PROBE_KEY=$probeKey;CF_OTLP_PROBE_CANARY=$canary} $root;$processes+=,$probe
                    $probeDeadline=[DateTimeOffset]::UtcNow.AddSeconds(20);$probeReady=$false
                    while([DateTimeOffset]::UtcNow -lt $probeDeadline){try{$status=Invoke-RestMethod 'http://127.0.0.1:18898/health/live' -Headers $probeHeaders;if($status.status -eq 'live'){$probeReady=$true;break}}catch{};Start-Sleep -Milliseconds 100}
                    if(-not $probeReady -or $probe.Id -eq $probeBefore){throw 'Actual telemetry probe process restart not proven.'}
                    $telemetryRestarts+=@{OldProcessId=$probeBefore;NewProcessId=$probe.Id};$ack=@{Id=$request.Id;Passed=$true;ProcessId=$probe.Id}
                }else{throw 'Unknown private fixture action.'}
                $ack|ConvertTo-Json|Set-Content (Join-Path $run 'control.ack.json') -Encoding UTF8;$handled[$request.Id]=$true
            }
        }
        Start-Sleep -Milliseconds 100
    }
    $nodeEvidence=Complete-P9NodeTestProcess -Process $node -ReportDirectory $run
    $report=Get-Content (Join-Path $run 'phase9-browser-verification.json') -Raw|ConvertFrom-Json
    if($report.Passed -ne $true -or @($report.Cases).Count -ne 3 -or $restarts.Count -ne 1 -or $telemetryRestarts.Count -ne 1){throw 'Feature browser/restart evidence incomplete.'}
    $deadline=[DateTimeOffset]::UtcNow.AddSeconds(30);$telemetry=$null
    while([DateTimeOffset]::UtcNow -lt $deadline){
        $telemetry=Invoke-RestMethod ('http://127.0.0.1:18898/evidence/'+$trace) -Headers $probeHeaders
        if($telemetry.ForbiddenDataObserved){throw 'Privacy canary was exported in telemetry.'}
        if(@($telemetry.Services).Count -eq 6 -and @($telemetry.Spans).Count -eq 4 -and $telemetry.MetricsObserved){break}
        Start-Sleep -Milliseconds 200
    }
    if(@($telemetry.Services).Count -ne 6 -or @($telemetry.Spans).Count -ne 4 -or -not $telemetry.MetricsObserved){throw 'Actual cross-owner OTLP export evidence incomplete.'}
    foreach($log in Get-ChildItem -LiteralPath $run -Filter '*.log' -File){if(Select-String -LiteralPath $log.FullName -SimpleMatch $canary -Quiet){throw 'Privacy canary was recorded in a service log.'}}
    $telemetry|ConvertTo-Json -Depth 5|Set-Content (Join-Path $run 'telemetry-evidence.json') -Encoding UTF8
    @{Notifications=$restarts;Telemetry=$telemetryRestarts}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $run 'process-restart.json') -Encoding UTF8
    $featureReport=@{Passed=$true;Cases=$report.Cases;ReportDirectory=$run;Telemetry='Passed';ProcessRestart='Passed';CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}
}catch{
    $primaryFailure=$_
    @{Passed=$false;Reason=$_.Exception.Message;ScriptStack=$_.ScriptStackTrace}|ConvertTo-Json|Set-Content (Join-Path $run 'failed-attempt.json') -Encoding UTF8
    throw
}finally{
    $cleanupErrors=@()
    try{
        foreach($process in @($node)+$processes){
            try{
                if($process){
                    if(-not $process.HasExited){$process.Kill();if(-not $process.WaitForExit(5000)){throw 'Owned child did not terminate within its cleanup budget.'}}
                    $process.Dispose()
                }
            }
            catch{$cleanupErrors+='Owned child process cleanup could not be confirmed.'}
        }
        foreach($entry in $owned){
            try{
                if($entry.Database -cne ($entry.Prefix+$id) -or $entry.Database -notmatch '^CommerceFlow(Distributed|Inventory|Payments|Notifications)Browser_[a-f0-9]{32}$'){throw 'Unsafe feature database cleanup.'}
                [Environment]::SetEnvironmentVariable(('ConnectionStrings__'+$entry.Owner),$entry.Connection)
                Assert-P10FixtureServer
                Assert-P10FixtureServer
        Invoke-P8DotNet -Arguments (@('ef','database','drop','--force','--no-build')+$entry.Ef)
            }catch{$cleanupErrors+='An owned generated SQL fixture could not be removed.'}
        }
        try{Remove-P8BrokerScope $broker}catch{$cleanupErrors+='Owned broker scope cleanup could not be confirmed.'}
        @{Passed=($cleanupErrors.Count -eq 0);Errors=$cleanupErrors}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $run 'feature-cleanup.json') -Encoding UTF8
        if($cleanupErrors.Count){
            if($primaryFailure){Write-Warning 'Feature fixture cleanup failed; the original failure is retained. See feature-cleanup.json.'}
            else{throw 'Feature fixture cleanup failed; see feature-cleanup.json.'}
        }elseif($featureReport -and -not $primaryFailure){$featureReport|ConvertTo-Json -Depth 5|Set-Content (Join-Path $root ('artifacts/phase'+$EvidencePhase+'/feature-browser-latest.json')) -Encoding UTF8}
    }finally{foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])};Pop-Location}
}

}
