$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/browser-fixture-auth.ps1')
$original=@{};foreach($name in @('Jwt__SigningKey','Jwt__Issuer','Jwt__Audience')){$original[$name]=[Environment]::GetEnvironmentVariable($name)}
$cases=@()
try{
    foreach($name in $original.Keys){[Environment]::SetEnvironmentVariable($name,$null)}
    $scope=Enter-BrowserFixtureJwt
    try{
        $first=$env:Jwt__SigningKey
        if([Convert]::FromBase64String($first).Length -ne 32){throw 'Fixture signing key must contain 32 random bytes.'};$cases+='standalone-key-configured'
        if($env:Jwt__Issuer -cne 'CommerceFlow' -or $env:Jwt__Audience -cne 'CommerceFlow.ApiClients'){throw 'Atomic fixture issuer/audience incorrect.'};$cases+='explicit-issuer-and-audience'
        & node -e "process.exit(process.env.Jwt__SigningKey && Buffer.from(process.env.Jwt__SigningKey,'base64').length===32 && process.env.Jwt__Issuer==='CommerceFlow' && process.env.Jwt__Audience==='CommerceFlow.ApiClients' ? 0 : 1)"
        if($LASTEXITCODE -ne 0){throw 'Spawned fixture host did not inherit authentication settings.'};$cases+='child-process-inherits-settings-without-secret-arguments'
    }finally{Exit-BrowserFixtureJwt $scope}
    if($null -ne [Environment]::GetEnvironmentVariable('Jwt__SigningKey')){throw 'Empty caller configuration was not restored.'};$cases+='empty-caller-restored'
    $env:Jwt__SigningKey='caller-only-sentinel';$env:Jwt__Issuer='caller-issuer';$env:Jwt__Audience='caller-audience'
    $scope=Enter-BrowserFixtureJwt
    try{if($env:Jwt__SigningKey -ceq $first -or $env:Jwt__SigningKey -ceq 'caller-only-sentinel'){throw 'Fixture reused another scope signing material.'};$cases+='fresh-key-for-independent-run'}
    finally{Exit-BrowserFixtureJwt $scope}
    if($env:Jwt__SigningKey -cne 'caller-only-sentinel' -or $env:Jwt__Issuer -cne 'caller-issuer' -or $env:Jwt__Audience -cne 'caller-audience'){throw 'Caller authentication settings changed after fixture exit.'};$cases+='existing-caller-settings-restored'
    $report=Join-Path $root ('artifacts/phase9/focused/browser-auth-'+[Guid]::NewGuid().ToString('N'));New-Item -ItemType Directory -Force $report|Out-Null
    @{Passed=$true;Cases=$cases;Count=$cases.Count;ContainsSecrets=$false}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $report 'verification.json') -Encoding UTF8
    Write-Output ('Browser fixture authentication checks passed: '+$cases.Count+'/'+$cases.Count+'. Evidence: '+$report)
}finally{Exit-BrowserFixtureJwt $original}
