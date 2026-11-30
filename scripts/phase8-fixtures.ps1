. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
# Shared fixture helpers. Only generated cf_phase8_* broker resources are deleted.
function New-P8Key {
    $bytes=New-Object byte[] 32;$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($bytes)}finally{$rng.Dispose()}
    [Convert]::ToBase64String($bytes)
}
function Invoke-P8DotNet([string[]]$Arguments) {
    & dotnet @Arguments
    if($LASTEXITCODE -ne 0){throw "dotnet $($Arguments[0]) failed (exit $LASTEXITCODE)."}
}
function New-P8BrokerScope {
    $setup=[Uri]$env:CF_TEST_RABBIT_SETUP_URI;$management=[Uri]$env:CF_TEST_RABBIT_MANAGEMENT_URL
    if(-not $setup.IsLoopback -or -not $management.IsLoopback){throw 'Fixture broker must be loopback.'}
    $headers=@{Authorization='Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([Uri]::UnescapeDataString($setup.UserInfo)))}
    $scope=@{Id=[Guid]::NewGuid().ToString('N');Headers=$headers;Management=$management;Users=@();Uris=@{};Created=$false}
    $scope.Vhost='cf_phase8_'+$scope.Id
    try {
        Invoke-RestMethod -Method Put -Uri ($management.ToString()+'api/vhosts/'+$scope.Vhost) -Headers $headers -ContentType application/json -Body '{}'|Out-Null
        $scope.Created=$true
        $user=[Uri]::UnescapeDataString($setup.UserInfo.Split(':')[0])
        Invoke-RestMethod -Method Put -Uri ($management.ToString()+"api/permissions/$($scope.Vhost)/$user") -Headers $headers -ContentType application/json -Body '{"configure":".*","write":".*","read":".*"}'|Out-Null
        $old=$env:CF_BROKER_PROVISION_URI
        try {
            $env:CF_BROKER_PROVISION_URI='amqp://'+$setup.UserInfo+'@'+$setup.Host+':'+$setup.Port+'/'+$scope.Vhost
            Invoke-P8DotNet -Arguments @('run','--project','tools/CommerceFlow.BrokerSetup','--no-build','--no-launch-profile')
        } finally {$env:CF_BROKER_PROVISION_URI=$old}
        foreach($owner in @('ordering','inventory','payments')) {
            $user='cf_'+$owner+'_'+$scope.Id;$password=(New-P8Key).Replace('/','_').Replace('+','-').TrimEnd('=')
            Invoke-RestMethod -Method Put -Uri ($management.ToString()+'api/users/'+$user) -Headers $headers -ContentType application/json -Body (@{password=$password;tags=''}|ConvertTo-Json)|Out-Null
            $scope.Users+=,$user
            $permission=@{configure='^$';write=('^cf\.'+$owner+'\.v1$');read=('^cf\.(ordering|inventory|payments)\.v1$|^cf\.'+$owner+'(\.error)?$')}
            Invoke-RestMethod -Method Put -Uri ($management.ToString()+"api/permissions/$($scope.Vhost)/$user") -Headers $headers -ContentType application/json -Body ($permission|ConvertTo-Json)|Out-Null
            $scope.Uris[$owner]='amqp://'+$user+':'+$password+'@'+$setup.Host+':'+$setup.Port+'/'+$scope.Vhost
        }
        return $scope
    } catch {Remove-P8BrokerScope $scope;throw}
}
function Remove-P8BrokerScope($Scope) {
    if(-not $Scope){return}
    if($Scope.Id -notmatch '^[a-f0-9]{32}$' -or $Scope.Vhost -cne ('cf_phase8_'+$Scope.Id)){throw 'Unsafe broker scope cleanup.'}
    if($Scope.Created){Invoke-RestMethod -Method Delete -Uri ($Scope.Management.ToString()+'api/vhosts/'+$Scope.Vhost) -Headers $Scope.Headers|Out-Null}
    foreach($user in $Scope.Users){
        if($user -notmatch ('^cf_(ordering|inventory|payments)_'+$Scope.Id+'$')){throw 'Unsafe broker user cleanup.'}
        Invoke-RestMethod -Method Delete -Uri ($Scope.Management.ToString()+'api/users/'+$user) -Headers $Scope.Headers|Out-Null
    }
}
function Start-P8Host([string]$Project,[string]$Url,[string]$Report,[string[]]$Extra=@()) {
    $dll=Join-Path $root "src/$Project/bin/Debug/net10.0/$Project.dll"
    $arguments=@(('"'+$dll+'"'),'--urls',$Url,'--environment','Development','--Logging:EventLog:LogLevel:Default','None')+$Extra
    # The runner owns setup credentials; independent app processes must not inherit them.
    $removed=@{}
    foreach($item in Get-ChildItem Env:){
        $name=$item.Name
        $remove=$name -like 'CF_*' -or $name -like 'CommerceFlowAdmin__*' -or $name -eq 'Notifications__SigningKey'
        if($Project -eq 'CommerceFlow.Web'){$remove=$remove -or $name -like 'ConnectionStrings__*' -or $name -like 'Services__*' -or $name -eq 'RabbitMQ__ConnectionUri' -or $name -eq 'Jwt__SigningKey'}
        elseif($Project -eq 'CommerceFlow.API'){$remove=$remove -or ($name -like 'ConnectionStrings__*' -and $name -ne 'ConnectionStrings__CommerceFlow')}
        else{
            $owner=if($Project -eq 'CommerceFlow.Inventory.API'){'Inventory'}else{'Payments'}
            $remove=$remove -or ($name -like 'ConnectionStrings__*' -and $name -ne ('ConnectionStrings__'+$owner)) -or ($name -like 'Services__*' -and $name -ne ('Services__'+$owner.ToLowerInvariant()+'__SigningKey')) -or $name -eq 'Jwt__SigningKey'
        }
        if($remove){$removed[$name]=$item.Value;[Environment]::SetEnvironmentVariable($name,$null)}
    }
    try{Start-Process dotnet -ArgumentList $arguments -WorkingDirectory (Split-Path $dll) @p10Window -PassThru -RedirectStandardOutput ($Report+'.log') -RedirectStandardError ($Report+'.error.log')}
    finally{foreach($name in $removed.Keys){[Environment]::SetEnvironmentVariable($name,$removed[$name])}}
}
function Wait-P8Http([string]$Url,[hashtable]$Headers=@{}) {
    $deadline=[DateTimeOffset]::UtcNow.AddSeconds(60)
    while([DateTimeOffset]::UtcNow -lt $deadline){
        try{if((Invoke-WebRequest $Url -UseBasicParsing -Headers $Headers -TimeoutSec 3).StatusCode -eq 200){return}}catch{}
        Start-Sleep -Milliseconds 200
    }
    throw "HTTP fixture did not become ready: $Url"
}
