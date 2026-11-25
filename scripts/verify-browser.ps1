$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$run=Join-Path $root ('artifacts/phase5/browser-'+[Guid]::NewGuid().ToString('N'))
$dbName='CommerceFlowBrowserTests_'+[Guid]::NewGuid().ToString('N')
$browserConnection="Server=(localdb)\MSSQLLocalDB;Database=$dbName;Integrated Security=true;Encrypt=true;TrustServerCertificate=true"
$ef=@('--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')
$processes=@()
$databaseTouched=$false
$names=@('ConnectionStrings__CommerceFlow','CommerceFlowAdmin__Email','CommerceFlowAdmin__Password','CF_BROWSER_ADMIN_EMAIL','CF_BROWSER_ADMIN_PASSWORD','CF_BROWSER_URL','CF_BROWSER_ARTIFACTS','CF_BROWSER_CHANNEL','CF_BROWSER_MAIL_OUTBOX','PLAYWRIGHT_BROWSERS_PATH')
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
    $edge=Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft/Edge/Application/msedge.exe'
    if(Test-Path -LiteralPath $edge){$env:CF_BROWSER_CHANNEL='msedge'}
    else{
        $env:CF_BROWSER_CHANNEL=''
        & node tests/CommerceFlow.BrowserTests/node_modules/playwright-core/cli.js install chromium --only-shell
        if($LASTEXITCODE -ne 0){throw 'Chromium installation failed.'}
    }
    & dotnet dev-certs https --check
    if($LASTEXITCODE -ne 0){DotNetStage -Arguments @('dev-certs','https')}
    # Only internally generated disposable databases can be selected or cleaned up.
    if($dbName -notmatch '^CommerceFlowBrowserTests_[0-9a-f]{32}$'){throw 'Unsafe browser database name.'}
    $env:ConnectionStrings__CommerceFlow=$browserConnection
    $env:CommerceFlowAdmin__Email='phase5-admin-'+[Guid]::NewGuid().ToString('N')+'@example.test'
    [byte[]]$random=New-Object byte[] 24
    $rng=[System.Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($random)}finally{$rng.Dispose()}
    $env:CommerceFlowAdmin__Password='BrowserOnly!'+[Convert]::ToBase64String($random)+'a9'
    $databaseTouched=$true
    DotNetStage -Arguments (@('ef','database','update','--no-build','--connection',$browserConnection)+$ef)
    DotNetStage -Arguments @('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--environment','Development','--seed=true','--provision-admin=true')
    foreach($port in @(18662,18696)){
        if(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue){throw "Browser fixture port $port is already in use."}
    }
    $apiDll=Join-Path $root 'src/CommerceFlow.API/bin/Debug/net10.0/CommerceFlow.API.dll'
    $webDll=Join-Path $root 'src/CommerceFlow.Web/bin/Debug/net10.0/CommerceFlow.Web.dll'
    $processes+=Start-Process dotnet -ArgumentList @(('"'+$apiDll+'"'),'--urls','http://127.0.0.1:18662','--environment','Development','--Commerce:EnableExpiryWorker','false','--Logging:EventLog:LogLevel:Default','None') -WorkingDirectory (Split-Path $apiDll) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run 'api.log') -RedirectStandardError (Join-Path $run 'api-error.log')
    $processes+=Start-Process dotnet -ArgumentList @(('"'+$webDll+'"'),'--urls','https://localhost:18696','--environment','Development','--CommerceApi:BaseUrl','http://127.0.0.1:18662/','--Logging:EventLog:LogLevel:Default','None') -WorkingDirectory (Split-Path $webDll) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $run 'web.log') -RedirectStandardError (Join-Path $run 'web-error.log')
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
        if(Get-NetTCPConnection -LocalPort 18696 -State Listen -ErrorAction SilentlyContinue){$webReady=$true;break}
        Start-Sleep -Milliseconds 500
    }
    if(-not $webReady){throw 'Browser Web fixture did not start.'}
    $env:CF_BROWSER_ADMIN_EMAIL=$env:CommerceFlowAdmin__Email
    $env:CF_BROWSER_ADMIN_PASSWORD=$env:CommerceFlowAdmin__Password
    $env:CF_BROWSER_URL='https://localhost:18696'
    $env:CF_BROWSER_ARTIFACTS=$run
    $env:CF_BROWSER_MAIL_OUTBOX=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CommerceFlow/PasswordResetOutbox'
    & node --test --test-concurrency=1 tests/CommerceFlow.BrowserTests/commerce.test.mjs
    if($LASTEXITCODE -ne 0){throw "Real browser acceptance failed. Reports: $run"}
    $report=Get-Content -LiteralPath (Join-Path $run 'browser-verification.json') -Raw|ConvertFrom-Json
    if($report.Passed -ne $true -or @($report.Cases).Count -ne 2){throw 'Incomplete browser acceptance evidence.'}
    foreach($screenshot in @('admin-overview.png','customer-order.png','mobile-catalog.png')){
        if(-not(Test-Path -LiteralPath (Join-Path $run $screenshot))){throw 'Browser screenshots missing.'}
    }
    @{Passed=$true;ReportDirectory=$run;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')} |
        ConvertTo-Json | Set-Content (Join-Path $root 'artifacts/phase5/browser-latest.json') -Encoding UTF8
}finally{
    foreach($process in $processes){if(-not $process.HasExited){Stop-Process -Id $process.Id -ErrorAction SilentlyContinue; $process.WaitForExit(5000)|Out-Null}}
    try{
        if($databaseTouched -and $dbName -match '^CommerceFlowBrowserTests_[0-9a-f]{32}$'){
            # EF 10 database drop has no --connection option. The design-time
            # factory reads this environment value; verify it before cleanup.
            if($env:ConnectionStrings__CommerceFlow -cne $browserConnection){throw 'Refusing cleanup with a changed browser connection.'}
            & dotnet ef database drop --force --no-build @ef
            if($LASTEXITCODE -ne 0){throw "Disposable browser database cleanup failed: $dbName"}
        }
    }finally{
        foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$previous[$name])}
        Pop-Location
    }
}




