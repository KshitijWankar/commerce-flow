# Shared browser fixture lifecycle; importing this file runs no verification.
function Invoke-CommerceStorefrontBrowserFixture {
param([ValidateSet('5','6','7','8','9')][string]$Phase='5',[ValidateSet('All','Affected','Administrator')][string]$CommerceSelection='All',[ValidateSet('5','6','7','8','9','10')][string]$EvidencePhase=$Phase)
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'browser-fixture-auth.ps1')
$jwtScope=$null
$run=Join-Path $root (('artifacts/phase'+$EvidencePhase+'/browser-')+[Guid]::NewGuid().ToString('N'))
$dbName='CommerceFlowBrowserTests_'+[Guid]::NewGuid().ToString('N')
$browserConnection=(New-P10TestConnection $dbName)
$ef=@('--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')
$processes=@()
$databaseTouched=$false
$notificationTouched=$false
$notificationConnection=$null
$remoteMail=$null
$notificationEf=@('--project','src/CommerceFlow.Notifications.Infrastructure','--startup-project','src/CommerceFlow.Notifications.Worker','--context','NotificationDbContext')
$names=@('ConnectionStrings__CommerceFlow','CommerceFlowAdmin__Email','CommerceFlowAdmin__Password','CF_BROWSER_ADMIN_EMAIL','CF_BROWSER_ADMIN_PASSWORD','CF_BROWSER_URL','CF_BROWSER_ARTIFACTS','CF_BROWSER_CHANNEL','CF_BROWSER_MAIL_OUTBOX','PLAYWRIGHT_BROWSERS_PATH','CF_BROWSER_PHASE','CF_BROWSER_API_URL','ConnectionStrings__Notifications','Notifications__SigningKey','Notifications__DeliveryProfile','Notifications__BaseUrl','Commerce__ProcessingProfile','CF_BROWSER_COMMERCE_SELECTION','Cache__Mode','Notifications__CommerceEnabled','Observability__Enabled','Resilience__ReadPoliciesEnabled')
$previous=@{}
foreach($name in $names){$previous[$name]=[Environment]::GetEnvironmentVariable($name)}
function DotNetStage([string[]]$Arguments){
    & dotnet @Arguments
    if($LASTEXITCODE -ne 0){throw "Browser fixture dotnet stage failed: $($Arguments[0])"}
}
Push-Location $root
try{
    $nodeVersion=& node --version
    if($LASTEXITCODE -ne 0 -or [int]($nodeVersion.TrimStart('v').Split('.')[0]) -lt 20){throw 'Node.js 20+ is required for browser acceptance.'}
    New-Item -ItemType Directory -Force $run | Out-Null
    & npm.cmd ci --prefix tests/CommerceFlow.BrowserTests --cache .local/npm --ignore-scripts --include=dev --no-fund --registry https://registry.npmjs.org
    if($LASTEXITCODE -ne 0){throw 'Browser dependency installation failed.'}
    $audit=& npm.cmd audit --prefix tests/CommerceFlow.BrowserTests --json --include=dev --audit-level=low --registry https://registry.npmjs.org
    $auditExit=$LASTEXITCODE
    $audit -join [Environment]::NewLine | Set-Content (Join-Path $run 'npm-audit.json') -Encoding UTF8
    $parsed=($audit -join [Environment]::NewLine)|ConvertFrom-Json
    if($auditExit -ne 0 -or $parsed.error -or $null -eq $parsed.metadata.vulnerabilities.total -or $parsed.metadata.vulnerabilities.total -ne 0){throw 'Browser dependency audit is not clean.'}
    $env:PLAYWRIGHT_BROWSERS_PATH=Join-Path $root '.local/playwright'
    $edge=if($env:OS -eq 'Windows_NT'){Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft/Edge/Application/msedge.exe'}else{'/nonexistent-commerceflow-edge'}
    if(Test-Path -LiteralPath $edge){$env:CF_BROWSER_CHANNEL='msedge'}
    else{
        $env:CF_BROWSER_CHANNEL=''
        & node tests/CommerceFlow.BrowserTests/node_modules/playwright-core/cli.js install chromium --only-shell
        if($LASTEXITCODE -ne 0){throw 'Chromium installation failed.'}
    }
    & dotnet dev-certs https --check
    if($LASTEXITCODE -ne 0){DotNetStage -Arguments @('dev-certs','https')}
    if($Phase -in @('7','8','9')){
        & dotnet dev-certs https --check --trust
        if($LASTEXITCODE -ne 0){DotNetStage -Arguments @('dev-certs','https','--trust')}
    }
    # Standalone execution must not depend on a parent verifier's JWT secret.
    $jwtScope=Enter-BrowserFixtureJwt
    $env:Commerce__ProcessingProfile='Atomic'
    $env:CF_BROWSER_COMMERCE_SELECTION=$CommerceSelection
    $env:Cache__Mode='Disabled';$env:Notifications__CommerceEnabled='false';$env:Observability__Enabled='false';$env:Resilience__ReadPoliciesEnabled='false'
    @{ProcessingProfile='Atomic';CacheMode='Disabled';Gateway='Not used';Selection=$CommerceSelection;CommerceDatabase=$dbName;Api='http://127.0.0.1:18662/';Web='https://localhost:18696';ApiClientBudgetSeconds=8;Authentication='Ephemeral per-run JWT; restored after cleanup'}|ConvertTo-Json|Set-Content (Join-Path $run 'commerce-fixture.json') -Encoding UTF8
    $env:Notifications__DeliveryProfile='Local'
    # Only internally generated disposable databases can be selected or cleaned up.
    if($dbName -notmatch '^CommerceFlowBrowserTests_[0-9a-f]{32}$'){throw 'Unsafe browser database name.'}
    $env:ConnectionStrings__CommerceFlow=$browserConnection
    $env:CommerceFlowAdmin__Email='phase5-admin-'+[Guid]::NewGuid().ToString('N')+'@example.test'
    [byte[]]$random=New-Object byte[] 24
    $rng=[System.Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($random)}finally{$rng.Dispose()}
    $env:CommerceFlowAdmin__Password='BrowserOnly!'+[Convert]::ToBase64String($random)+'a9'
    $databaseTouched=$true
    DotNetStage -Arguments (@('ef','database','update','--no-build')+$ef)
    DotNetStage -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true','--provision-admin=true')
    if($Phase -in @('7','8','9')){
        $notificationName='CommerceFlowNotificationsBrowser_'+[Guid]::NewGuid().ToString('N')
        if($notificationName -notmatch '^CommerceFlowNotificationsBrowser_[a-f0-9]{32}$'){throw 'Unsafe notification fixture database.'}
        $notificationConnection=(New-P10TestConnection $notificationName)
        $env:ConnectionStrings__Notifications=$notificationConnection
        $rng=[Security.Cryptography.RandomNumberGenerator]::Create()
        [byte[]]$machineKey=New-Object byte[] 32
        try{$rng.GetBytes($machineKey)}finally{$rng.Dispose()}
        $env:Notifications__SigningKey=[Convert]::ToBase64String($machineKey)
        $remoteMail=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) ('CommerceFlow/NotificationsBrowser_'+[Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force $remoteMail|Out-Null
        $notificationTouched=$true
        DotNetStage -Arguments (@('ef','database','update','--no-build')+$notificationEf)
    }
    foreach($port in @(18662,18696)+$(if($Phase -in @('7','8','9')){@(18744)}else{@()})){
        if(Test-P10ListeningPort -Port $port){throw "Browser fixture port $port is already in use."}
    }
    $apiDll=Join-Path $root 'src/CommerceFlow.API/bin/Debug/net10.0/CommerceFlow.API.dll'
    $webDll=Join-Path $root 'src/CommerceFlow.Web/bin/Debug/net10.0/CommerceFlow.Web.dll'
    $processes+=Start-Process dotnet -ArgumentList @(('"'+$apiDll+'"'),'--urls','http://127.0.0.1:18662','--environment','Development','--Commerce:EnableExpiryWorker','false','--Logging:EventLog:LogLevel:Default','None','--Logging:Console:FormatterOptions:TimestampFormat','yyyy-MM-ddTHH:mm:ss.fffZ','--Logging:Console:FormatterOptions:UseUtcTimestamp','true') -WorkingDirectory (Split-Path $apiDll) @p10Window -PassThru -RedirectStandardOutput (Join-Path $run 'api.log') -RedirectStandardError (Join-Path $run 'api-error.log')
    $processes+=Start-Process dotnet -ArgumentList @(('"'+$webDll+'"'),'--urls','https://localhost:18696','--environment','Development','--CommerceApi:BaseUrl','http://127.0.0.1:18662/','--Logging:EventLog:LogLevel:Default','None','--Logging:Console:FormatterOptions:TimestampFormat','yyyy-MM-ddTHH:mm:ss.fffZ','--Logging:Console:FormatterOptions:UseUtcTimestamp','true') -WorkingDirectory (Split-Path $webDll) @p10Window -PassThru -RedirectStandardOutput (Join-Path $run 'web.log') -RedirectStandardError (Join-Path $run 'web-error.log')
    if($Phase -in @('7','8','9')){
        $workerDll=Join-Path $root 'src/CommerceFlow.Notifications.Worker/bin/Debug/net10.0/CommerceFlow.Notifications.Worker.dll'
        $processes+=Start-Process dotnet -ArgumentList @(('"'+$workerDll+'"'),'--urls','https://localhost:18744','--environment','Development','--Notifications:OutboxDirectory',('"'+$remoteMail+'"'),'--Logging:EventLog:LogLevel:Default','None','--Logging:Console:FormatterOptions:TimestampFormat','yyyy-MM-ddTHH:mm:ss.fffZ','--Logging:Console:FormatterOptions:UseUtcTimestamp','true') -WorkingDirectory (Split-Path $workerDll) @p10Window -PassThru -RedirectStandardOutput (Join-Path $run 'notifications.log') -RedirectStandardError (Join-Path $run 'notifications-error.log')
    }
    $ready=$false
    for($attempt=0;$attempt -lt 30;$attempt++){
        try{
            $response=Invoke-WebRequest 'http://127.0.0.1:18662/health/live' -UseBasicParsing -TimeoutSec 2
            if($response.StatusCode -eq 200){$ready=$true;break}
        }catch{}
        Start-Sleep -Milliseconds 500
    }
    if(-not $ready){throw 'Browser API fixture did not start.'}
    $webReady=$false
    for($attempt=0;$attempt -lt 30;$attempt++){
        if(Test-P10ListeningPort -Port 18696){$webReady=$true;break}
        Start-Sleep -Milliseconds 500
    }
    if(-not $webReady){throw 'Browser Web fixture did not start.'}
    $env:CF_BROWSER_ADMIN_EMAIL=$env:CommerceFlowAdmin__Email
    $env:CF_BROWSER_ADMIN_PASSWORD=$env:CommerceFlowAdmin__Password
    $env:CF_BROWSER_URL='https://localhost:18696'
    $env:CF_BROWSER_PHASE=$Phase
    $env:CF_BROWSER_API_URL='http://127.0.0.1:18662/'
    $env:CF_BROWSER_ARTIFACTS=$run
    $env:CF_BROWSER_MAIL_OUTBOX=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CommerceFlow/PasswordResetOutbox'
    $variantOutput=& node --test --test-reporter=tap tests/CommerceFlow.BrowserTests/variant-selection.test.mjs
    $variantExit=$LASTEXITCODE
    $variantOutput|Set-Content (Join-Path $run 'variant-tests.tap') -Encoding UTF8
    $variantOutput|Write-Output
    if($variantExit -ne 0){throw 'Focused variant-selection browser regression failed.'}
    $commerceOutput=& node --test --test-concurrency=1 --test-reporter=tap tests/CommerceFlow.BrowserTests/commerce.test.mjs
    $commerceExit=$LASTEXITCODE
    $commerceOutput|Set-Content (Join-Path $run 'commerce-tests.tap') -Encoding UTF8
    $commerceOutput|Write-Output
    if($commerceExit -ne 0){throw "Real browser acceptance failed. Reports: $run"}
    if($CommerceSelection -ne 'All'){
        $group=if($CommerceSelection -eq 'Administrator'){'administrator'}else{'affected'}
        $expected=if($CommerceSelection -eq 'Administrator'){1}else{2}
        $focused=Get-Content (Join-Path $run ('commerce-'+$group+'-verification.json')) -Raw|ConvertFrom-Json
        if($focused.Passed -ne $true -or @($focused.Cases).Count -ne $expected){throw 'All selected real browser cases must pass.'}
        @{Passed=$true;ReportDirectory=$run;Cases=$focused.Cases;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $root ('artifacts/phase'+$EvidencePhase+'/commerce-'+$group+'-latest.json')) -Encoding UTF8
        return # finally still removes only this fixture; never publish complete browser evidence.
    }
    $report=Get-Content -LiteralPath (Join-Path $run 'browser-verification.json') -Raw|ConvertFrom-Json
    if($report.Passed -ne $true -or @($report.Cases).Count -ne $(if($Phase -in @('6','7','8','9')){4}else{2})){throw 'Incomplete browser acceptance evidence.'}
    foreach($screenshot in @('admin-overview.png','customer-order.png','mobile-catalog.png')){
        if(-not(Test-Path -LiteralPath (Join-Path $run $screenshot))){throw 'Browser screenshots missing.'}
    }
    if($Phase -in @('6','7','8','9')){
        foreach($name in @('phase6-last-unit-recovery.png','phase6-price-review.png')){
            if(-not(Test-Path -LiteralPath (Join-Path $run $name))){throw 'Phase 6 browser screenshots missing.'}
        }
    }
    if($Phase -in @('7','8','9')){
        $workerReady=$false
        for($attempt=0;$attempt -lt 30;$attempt++){
            try{if((Invoke-WebRequest 'https://localhost:18744/health/live' -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200){$workerReady=$true;break}}catch{}
            Start-Sleep -Milliseconds 500
        }
        if(-not $workerReady){throw 'Notification HTTPS fixture did not become ready.'}
        # The completed commerce group has consumed the per-IP account budget.
        # Isolate the new browser group with a fresh Web host/session store while
        # keeping the production limiter and existing database/security settings.
        $originalWeb=$processes[1]
        if(-not $originalWeb.HasExited){
            Stop-Process -Id $originalWeb.Id
            if(-not $originalWeb.WaitForExit(5000)){throw 'Previous Web fixture did not stop.'}
        }
        $originalApi=$processes[0]
        if(-not $originalApi.HasExited){Stop-Process -Id $originalApi.Id;$originalApi.WaitForExit(5000)|Out-Null}
        $processes+=Start-Process dotnet -ArgumentList @(('"'+$apiDll+'"'),'--urls','http://127.0.0.1:18662','--environment','Development','--Commerce:EnableExpiryWorker','false','--Notifications:DeliveryProfile','Remote','--Notifications:BaseUrl','https://localhost:18744/','--Logging:EventLog:LogLevel:Default','None','--Logging:Console:FormatterOptions:TimestampFormat','yyyy-MM-ddTHH:mm:ss.fffZ','--Logging:Console:FormatterOptions:UseUtcTimestamp','true') -WorkingDirectory (Split-Path $apiDll) @p10Window -PassThru -RedirectStandardOutput (Join-Path $run 'remote-api.log') -RedirectStandardError (Join-Path $run 'remote-api-error.log')
        $remoteReady=$false
        for($attempt=0;$attempt -lt 30;$attempt++){
            try{if((Invoke-WebRequest 'http://127.0.0.1:18662/health/live' -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200){$remoteReady=$true;break}}catch{}
            Start-Sleep -Milliseconds 500
        }
        if(-not $remoteReady){throw 'Remote profile API did not start.'}
        $processes+=Start-Process dotnet -ArgumentList @(('"'+$webDll+'"'),'--urls','https://localhost:18696','--environment','Development','--CommerceApi:BaseUrl','http://127.0.0.1:18662/','--Logging:EventLog:LogLevel:Default','None','--Logging:Console:FormatterOptions:TimestampFormat','yyyy-MM-ddTHH:mm:ss.fffZ','--Logging:Console:FormatterOptions:UseUtcTimestamp','true') -WorkingDirectory (Split-Path $webDll) @p10Window -PassThru -RedirectStandardOutput (Join-Path $run 'remote-web.log') -RedirectStandardError (Join-Path $run 'remote-web-error.log')
        $remoteWebReady=$false
        for($attempt=0;$attempt -lt 30;$attempt++){
            try{if((Invoke-WebRequest 'https://localhost:18696/Account/Forgot' -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200){$remoteWebReady=$true;break}}catch{}
            Start-Sleep -Milliseconds 500
        }
        if(-not $remoteWebReady){throw 'Isolated remote Web fixture did not start.'}
        # Save only non-secret fixture topology; no signing keys, credentials,
        # recipient addresses, tokens or protected payloads enter the reports.
        @{CommerceDatabase=$dbName;NotificationDatabase=$notificationName;DeliveryProfile='Remote';
            CommerceApi='http://127.0.0.1:18662/';NotificationApi='https://localhost:18744/';Web='https://localhost:18696';
            PrivateMailDirectoryName=(Split-Path $remoteMail -Leaf);WebBudget='Independent host; production limit unchanged'}|
            ConvertTo-Json|Set-Content (Join-Path $run 'remote-fixture.json') -Encoding UTF8
        $env:CF_BROWSER_MAIL_OUTBOX=$remoteMail
        & node --test tests/CommerceFlow.BrowserTests/remote-recovery.test.mjs
        if($LASTEXITCODE -ne 0){throw 'Remote delivery browser acceptance failed.'}
        $remote=Get-Content (Join-Path $run 'remote-browser-verification.json') -Raw|ConvertFrom-Json
        if($remote.Passed -ne $true -or @($remote.Cases).Count -ne 1 -or -not(Test-Path (Join-Path $run 'remote-recovery.png'))){throw 'Remote browser evidence incomplete.'}
    }
    @{Passed=$true;ReportDirectory=$run;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')} |
        ConvertTo-Json | Set-Content (Join-Path $root ('artifacts/phase'+$EvidencePhase+'/browser-latest.json')) -Encoding UTF8
}finally{
    # Restore caller authentication even if a later process/database cleanup fails.
    if($null -ne $jwtScope){Exit-BrowserFixtureJwt -Previous $jwtScope}
    foreach($process in $processes){if(-not $process.HasExited){Stop-Process -Id $process.Id -ErrorAction SilentlyContinue; $process.WaitForExit(5000)|Out-Null}}
    try{
        if($notificationTouched -and $notificationName -match '^CommerceFlowNotificationsBrowser_[a-f0-9]{32}$'){
            if($env:ConnectionStrings__Notifications -cne $notificationConnection){throw 'Refusing changed notification cleanup connection.'}
            Assert-P10FixtureServer
            & dotnet ef database drop --force --no-build @notificationEf
            if($LASTEXITCODE -ne 0){throw 'Generated notification fixture cleanup failed.'}
        }
        if($remoteMail -and (Test-Path -LiteralPath $remoteMail)){
            $target=[IO.Path]::GetFullPath($remoteMail)
            $allowed=[IO.Path]::GetFullPath((Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CommerceFlow'))
            if((Split-Path $target -Parent) -cne $allowed -or (Split-Path $target -Leaf) -notmatch '^NotificationsBrowser_[a-f0-9]{32}$'){throw 'Unsafe private fixture cleanup path.'}
            Remove-Item -LiteralPath $target -Recurse -Force
        }
        if($databaseTouched -and $dbName -match '^CommerceFlowBrowserTests_[0-9a-f]{32}$'){
            # EF 10 database drop has no --connection option. The design-time
            # factory reads this environment value; verify it before cleanup.
            if($env:ConnectionStrings__CommerceFlow -cne $browserConnection){throw 'Refusing cleanup with a changed browser connection.'}
            Assert-P10FixtureServer
            & dotnet ef database drop --force --no-build @ef
            if($LASTEXITCODE -ne 0){throw "Disposable browser database cleanup failed: $dbName"}
        }
    }finally{
        foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])}
        Pop-Location
    }
}





}
