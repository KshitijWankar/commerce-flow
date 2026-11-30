#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Project,
    [Parameter(Mandatory=$true)][string]$StateDirectory,
    [ValidateSet('Atomic','Distributed')][string]$Profile='Atomic',
    [switch]$TrustAcceptanceCa,
    [switch]$UseLocalOperatorCandidate
)
$ErrorActionPreference='Stop'
if($env:NODE_TLS_REJECT_UNAUTHORIZED -eq '0'){throw 'Global Node TLS validation bypass is not allowed.'}
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
if($env:OS -ne 'Windows_NT'){throw 'This additional packaged browser entry point currently requires Windows certificate trust. The Linux baseline browser job remains separate.'}
if($Project -cnotmatch '^commerceflow-acceptance-[a-f0-9]{32}$'){throw 'Mutable browser workflows require a newly owned acceptance lab.'}
$root=Split-Path $PSScriptRoot -Parent
$state=[IO.Path]::GetFullPath((Join-Path $root $StateDirectory))
if(-not $state.StartsWith((Join-Path $root '.local')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Expected private workspace state.'}
$output=Join-Path $root ('artifacts/phase10/packaged-browser-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $output|Out-Null
$names=@('CF_STATE','CF_PROFILE','CF_CACHE_MODE','CF_SQL_IMAGE','CF_EXPECTED_DEPLOYMENT_ID','CF_PRIVATE_SUBNET','CF_GATEWAY_IP','CommerceFlowAdmin__Email','CommerceFlowAdmin__Password','CF_BROWSER_ADMIN_EMAIL','CF_BROWSER_ADMIN_PASSWORD','CF_BROWSER_URL','CF_BROWSER_API_URL','CF_BROWSER_ARTIFACTS','CF_BROWSER_CHANNEL','CF_BROWSER_PHASE','CF_BROWSER_COMMERCE_SELECTION','CF_BROWSER_SECURED_DEMO','CF_BROWSER_MAIL_OUTBOX','CF_BROWSER_MAIL_CONTAINER','NODE_EXTRA_CA_CERTS','CF_DISTRIBUTED_BROWSER_STAGE','CF_TEST_BROKER_PROJECT','CF_TEST_BROKER_CONTAINER')
$saved=@{};foreach($name in $names){$saved[$name]=[Environment]::GetEnvironmentVariable($name)}
$added=$false;$certificate=$null;$store=$null;$passed=$false
Push-Location $root
try{
    $certificate=New-Object Security.Cryptography.X509Certificates.X509Certificate2 (Join-Path $state 'trust/ca.crt')
    $store=New-Object Security.Cryptography.X509Certificates.X509Store('Root','CurrentUser');$store.Open('ReadWrite')
    $present=$store.Certificates.Find('FindByThumbprint',$certificate.Thumbprint,$false).Count -gt 0
    if(-not $present){
        if(-not $TrustAcceptanceCa){throw 'Review the generated public CA, then explicitly pass -TrustAcceptanceCa to trust it only for this acceptance run.'}
        $store.Add($certificate);$added=$true
    }
    $env:CF_STATE=$state;$env:CF_PROFILE=$Profile;$env:CF_CACHE_MODE=if($Profile -eq 'Distributed'){'Redis'}else{'Disabled'};$network=Get-P10DeploymentNetwork $Project $Profile;$env:CF_PRIVATE_SUBNET=$network.Subnet;$env:CF_GATEWAY_IP=$network.Gateway
    $env:CF_SQL_IMAGE=[IO.File]::ReadAllText((Join-Path $state 'sql-image.txt')).Trim()
    $env:CF_EXPECTED_DEPLOYMENT_ID=[IO.File]::ReadAllText((Join-Path $state 'deployment-id')).Trim()
    $env:CommerceFlowAdmin__Email='phase10-admin-'+[Guid]::NewGuid().ToString('N')+'@example.test'
    $bytes=New-Object byte[] 32;$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
    $env:CommerceFlowAdmin__Password='DemoOnly!'+[Convert]::ToBase64String($bytes)+'a9'
    $compose=@('compose','-p',$Project,'-f','infra/compose/compose.yml')
    if($Profile -eq 'Distributed'){$compose+=@('-f','infra/compose/acceptance.yml','--profile','distributed')}
    $operatorArguments=@('--profile','tools','run','--rm')
    if($UseLocalOperatorCandidate){
        $candidate=Join-Path $root '.local/phase10-operator-diagnostic'
        if(-not(Test-Path (Join-Path $candidate 'CommerceFlow.Deployment.dll'))){throw 'Build the explicitly audited local operator candidate first.'}
        $operatorArguments+=@('--volume',($candidate+':/app:ro'))
    }
    & docker @compose @operatorArguments operator verify
    if($LASTEXITCODE -ne 0){throw 'Owned lab verification failed before administrator provisioning.'}
    & docker @compose run --rm --no-deps -e CommerceFlowAdmin__Email -e CommerceFlowAdmin__Password api --provision-admin=true
    if($LASTEXITCODE -ne 0){throw 'Ephemeral demo administrator provisioning failed.'}
    $env:CF_BROWSER_ADMIN_EMAIL=$env:CommerceFlowAdmin__Email;$env:CF_BROWSER_ADMIN_PASSWORD=$env:CommerceFlowAdmin__Password
    $env:CF_BROWSER_URL='https://localhost:7443/';$env:CF_BROWSER_API_URL='https://localhost:7443/';$env:CF_BROWSER_ARTIFACTS=$output
    $env:CF_BROWSER_MAIL_OUTBOX=Join-Path $state 'browser-mail';New-Item -ItemType Directory -Force $env:CF_BROWSER_MAIL_OUTBOX|Out-Null
    $env:CF_BROWSER_MAIL_CONTAINER=$Project+'-notifications-1'
    $env:NODE_EXTRA_CA_CERTS=Join-Path $state 'trust/ca.crt'
    $env:CF_BROWSER_CHANNEL='msedge';$env:CF_BROWSER_PHASE='9';$env:CF_BROWSER_COMMERCE_SELECTION='Administrator';$env:CF_BROWSER_SECURED_DEMO='true'
    if($Profile -eq 'Distributed'){
        $env:CF_DISTRIBUTED_BROWSER_STAGE='All';$env:CF_TEST_BROKER_PROJECT=$Project;$env:CF_TEST_BROKER_CONTAINER=$Project+'-rabbitmq-1'
        & node --test --test-concurrency=1 --test-reporter=tap tests/CommerceFlow.BrowserTests/distributed-commerce.test.mjs | Tee-Object (Join-Path $output 'packaged.tap')
        if($LASTEXITCODE -ne 0){throw 'Actual packaged Distributed browser workflows failed.'}
        $report=Get-Content (Join-Path $output 'distributed-browser-verification.json') -Raw|ConvertFrom-Json
        if($report.Passed -ne $true -or @($report.Cases).Count -ne 5){throw 'Five packaged Distributed browser identities are required.'}
    }else{
        & node --test --test-concurrency=1 --test-reporter=tap tests/CommerceFlow.BrowserTests/commerce.test.mjs | Tee-Object (Join-Path $output 'packaged.tap')
        if($LASTEXITCODE -ne 0){throw 'Actual packaged customer/admin workflow failed.'}
        $report=Get-Content (Join-Path $output 'commerce-administrator-verification.json') -Raw|ConvertFrom-Json
        if($report.Passed -ne $true -or @($report.Cases).Count -ne 1){throw 'Packaged browser completion evidence is missing.'}
    }
    $passed=$true
}finally{
    $removed=-not $added
    if($store){$store.Close()}
    if($added -and $certificate){
        & certutil.exe -f -user -delstore Root $certificate.Thumbprint | Out-Null
        if($LASTEXITCODE -eq 0){
            $check=New-Object Security.Cryptography.X509Certificates.X509Store('Root','CurrentUser');$check.Open('ReadOnly')
            try{$removed=$check.Certificates.Find('FindByThumbprint',$certificate.Thumbprint,$false).Count -eq 0}finally{$check.Close()}
        }
        if(-not $removed){Write-Warning ('Temporary acceptance CA cleanup requires attention: '+$certificate.Thumbprint)}
    }
    if($store){$store.Close()};if($certificate){$certificate.Dispose()}
    foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$saved[$name])}
    @{Passed=($passed -and $removed);Profile=$Profile;NormalBrowserTlsValidation=$true;TemporaryAcceptanceCaRemoved=$removed;Project=$Project;BaselineReplacement=$false;OperatorFromMountedCandidate=[bool]$UseLocalOperatorCandidate;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $output 'summary.json') -Encoding UTF8
    Pop-Location
    if($passed -and -not $removed){throw 'Temporary acceptance CA cleanup failed; browser acceptance cannot pass.'}
}
