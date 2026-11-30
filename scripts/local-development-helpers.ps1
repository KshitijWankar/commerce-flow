# Windows-only local operations; no database/volume/container deletion commands.
function New-CfLocalKey {
    [byte[]]$bytes=New-Object byte[] 32;$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
    try{$rng.GetBytes($bytes);return [Convert]::ToBase64String($bytes)}finally{$rng.Dispose();[Array]::Clear($bytes,0,$bytes.Length)}
}
function ConvertFrom-CfLocalSecure([Security.SecureString]$Value){
    $pointer=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try{return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)}finally{[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)}
}
function Set-CfLocalPrivateDirectory([string]$Path){
    [void][IO.Directory]::CreateDirectory($Path)
    $acl=New-Object Security.AccessControl.DirectorySecurity;$acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,(New-Object Security.Principal.SecurityIdentifier('S-1-5-18')))){
        $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')))
    }
    (Get-Item -LiteralPath $Path).SetAccessControl($acl)
}
function Invoke-CfLocalEnvironment([hashtable]$Settings,[scriptblock]$Body){
    $saved=@{}
    foreach($entry in Get-ChildItem Env:){
        if($entry.Name -match '^(CF_|DOTNET_ENVIRONMENT$|Messaging__|ASPNETCORE_|ConnectionStrings__|Services__|Jwt__|RabbitMQ__|Notifications__|Commerce__|CommerceFlowAdmin__|CommerceApi__|Gateway__|GatewayForwarding__|Cache__|Observability__|Resilience__|OTEL_)'){$saved[$entry.Name]=$entry.Value;[Environment]::SetEnvironmentVariable($entry.Name,$null)}
    }
    foreach($name in $Settings.Keys){if(-not $saved.ContainsKey($name)){$saved[$name]=[Environment]::GetEnvironmentVariable($name)};[Environment]::SetEnvironmentVariable($name,[string]$Settings[$name])}
    try{& $Body}finally{foreach($name in $saved.Keys){[Environment]::SetEnvironmentVariable($name,$saved[$name])}}
}
function Invoke-CfLocalDocker([string[]]$Arguments){
    $ErrorActionPreference='Continue';$PSNativeCommandUseErrorActionPreference=$false
    $output=@(& docker @Arguments 2>&1)
    return @{ExitCode=$LASTEXITCODE;Output=($output|ForEach-Object {$_.ToString()}) -join "`n"}
}
function Get-CfLocalContainer([string]$Name,[string]$Service){
    $result=Invoke-CfLocalDocker @('inspect',$Name)
    if($result.ExitCode -ne 0){if($result.Output -match 'No such (object|container)'){return $null};throw 'Docker inspection unavailable; no infrastructure changes made.'}
    try{$item=@($result.Output|ConvertFrom-Json)[0]}catch{throw 'Invalid Docker inspection response.'}
    if($item.Config.Labels.'com.docker.compose.project' -cne 'commerceflow-development' -or $item.Config.Labels.'com.docker.compose.service' -cne $Service){throw 'Development container ownership mismatch.'}
    return $item
}
function Get-CfLocalContainerSetting($Container,[string]$Name){
    if($null -eq $Container){return $null}
    $entry=@($Container.Config.Env|Where-Object {$_.StartsWith($Name+'=',[StringComparison]::Ordinal)})
    if($entry.Count -ne 1){throw 'Existing owned container lacks expected configuration; do not reset its volume.'}
    return $entry[0].Substring($Name.Length+1)
}
function Read-CfLocalUserSecret([string]$Root,[string]$Project,[string]$Key){
    [xml]$projectXml=Get-Content -LiteralPath (Join-Path $Root ('src/'+$Project+'/'+$Project+'.csproj'))
    $id=@($projectXml.Project.PropertyGroup.UserSecretsId|Where-Object {$_})|Select-Object -First 1
    if(-not $id){return $null}
    $path=Join-Path ([Environment]::GetFolderPath('ApplicationData')) ('Microsoft/UserSecrets/'+$id+'/secrets.json')
    if(-not(Test-Path -LiteralPath $path)){return $null}
    try{$data=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json}catch{throw 'Existing User Secrets cannot be read; configuration was not overwritten.'}
    $flat=$data.PSObject.Properties[$Key];if($flat){return [string]$flat.Value}
    foreach($part in $Key.Split(':')){if($null -eq $data){return $null};$property=$data.PSObject.Properties[$part];if(-not $property){return $null};$data=$property.Value}
    return [string]$data
}
function Set-CfLocalDatabaseTransport($Configuration){
    # Only this Windows LocalDB launcher opts out of SQL transport encryption.
    # Validate both endpoints before changing either; never apply to remote/production SQL.
    Assert-CfLocalConnections $Configuration
    $changed=$false
    foreach($name in @('CoreConnection','NotificationConnection')){
        $builder=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($Configuration.Public.$name)
        $builder.Encrypt=$false
        $value=$builder.ConnectionString
        if($Configuration.Public.$name -cne $value){$Configuration.Public.$name=$value;$changed=$true}
    }
    return $changed
}
function Save-CfLocalSettings($Settings,[string]$Path){
    # Preserve the previous encrypted profile if serialization fails; publish atomically.
    $temporary=Join-Path (Split-Path $Path -Parent) ([Guid]::NewGuid().ToString('N')+'.clixml.tmp')
    try{
        $Settings|Export-Clixml -LiteralPath $temporary
        if(Test-Path -LiteralPath $Path){[IO.File]::Replace($temporary,$Path,[NullString]::Value)}
        else{[IO.File]::Move($temporary,$Path)}
    }finally{if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary}}
}
function Get-CfLocalSettings([string]$Root,[string]$PrivateRoot){
    $path=Join-Path $PrivateRoot 'settings.clixml'
    if(Test-Path -LiteralPath $path){
        $stored=Import-Clixml -LiteralPath $path
        if($stored.Version -ne 1 -or $stored.Workspace -cne $Root -or $stored.Secrets -isnot [Security.SecureString]){throw 'Private local configuration does not match this workspace.'}
        $secrets=ConvertFrom-CfLocalSecure $stored.Secrets|ConvertFrom-Json
        $configuration=@{Public=$stored;Secrets=$secrets}
        if(Set-CfLocalDatabaseTransport $configuration){Save-CfLocalSettings $stored $path}
        return $configuration
    }
    $rabbit=Get-CfLocalContainer 'commerceflow-development-rabbitmq-1' 'rabbitmq'
    $redis=Get-CfLocalContainer 'commerceflow-development-redis-1' 'redis'
    $user=if($rabbit){Get-CfLocalContainerSetting $rabbit 'RABBITMQ_DEFAULT_USER'}else{'cf_local_setup'}
    $rabbitPassword=if($rabbit){Get-CfLocalContainerSetting $rabbit 'RABBITMQ_DEFAULT_PASS'}else{$null}
    if(-not $rabbit){
        $volume=Invoke-CfLocalDocker @('volume','ls','--filter','name=commerceflow-development_broker-data','--format','{{.Name}}')
        if($volume.ExitCode -ne 0){throw 'Cannot check persistent broker volume ownership.'}
        if($volume.Output -split "`n" -ccontains 'commerceflow-development_broker-data'){
            $user=Read-Host 'Existing broker volume: enter its setup username'
            $secure=Read-Host 'Existing broker setup password (not stored in shell history)' -AsSecureString
            try{$rabbitPassword=ConvertFrom-CfLocalSecure $secure}finally{$secure.Dispose()}
        }else{$rabbitPassword=New-CfLocalKey}
    }
    if([string]::IsNullOrWhiteSpace($user) -or [string]::IsNullOrWhiteSpace($rabbitPassword)){throw 'Broker credentials are required; no reset is performed.'}
    $jwt=Read-CfLocalUserSecret $Root 'CommerceFlow.API' 'Jwt:SigningKey';if(-not $jwt){$jwt=New-CfLocalKey}
    $notice=Read-CfLocalUserSecret $Root 'CommerceFlow.API' 'Notifications:SigningKey'
    $workerNotice=Read-CfLocalUserSecret $Root 'CommerceFlow.Notifications.Worker' 'Notifications:SigningKey'
    if($notice -and $workerNotice -and $notice -cne $workerNotice){throw 'Existing API/Notifications keys disagree; resolve User Secrets before setup.'}
    if(-not $notice){$notice=if($workerNotice){$workerNotice}else{New-CfLocalKey}}
    $hint=Read-CfLocalUserSecret $Root 'CommerceFlow.Web' 'Notifications:HintSigningKey';if(-not $hint){$hint=New-CfLocalKey}
    foreach($key in @($jwt,$notice,$hint)){if([Convert]::FromBase64String($key).Length -lt 32){throw 'Existing service/JWT key is too short.'}}
    if(@(@($jwt,$notice,$hint)|Select-Object -Unique).Count -ne 3){throw 'JWT, delivery and hint keys must be distinct.'}
    $core=Read-CfLocalUserSecret $Root 'CommerceFlow.API' 'ConnectionStrings:CommerceFlow'
    if(-not $core){$core='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true;Encrypt=False;TrustServerCertificate=true'}
    $delivery=Read-CfLocalUserSecret $Root 'CommerceFlow.Notifications.Worker' 'ConnectionStrings:Notifications'
    if(-not $delivery){$delivery='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true;Encrypt=False;TrustServerCertificate=true'}
    $secrets=@{Jwt=$jwt;Delivery=$notice;Hint=$hint;RabbitUser=$user;RabbitPassword=$rabbitPassword;RedisPassword=$(if($redis){Get-CfLocalContainerSetting $redis 'CF_REDIS_PASSWORD'}else{New-CfLocalKey})}
    $public=[pscustomobject]@{Version=1;Workspace=$Root;CoreConnection=$core;NotificationConnection=$delivery;Issuer=$(if($value=Read-CfLocalUserSecret $Root 'CommerceFlow.API' 'Jwt:Issuer'){$value}else{'CommerceFlow'});Audience=$(if($value=Read-CfLocalUserSecret $Root 'CommerceFlow.API' 'Jwt:Audience'){$value}else{'CommerceFlow.ApiClients'});Secrets=(ConvertTo-SecureString ($secrets|ConvertTo-Json -Compress) -AsPlainText -Force)}
    [void](Set-CfLocalDatabaseTransport @{Public=$public})
    Save-CfLocalSettings $public $path
    return @{Public=$public;Secrets=[pscustomobject]$secrets}
}
function Assert-CfLocalConnections($Configuration){
    foreach($entry in @(@('CoreConnection','CommerceFlow'),@('NotificationConnection','CommerceFlowNotifications'))){
        $cs=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($Configuration.Public.($entry[0]))
        $unsafe=($cs.DataSource -ine '(localdb)\MSSQLLocalDB') -or (-not $cs.IntegratedSecurity)
        $unsafe=$unsafe -or (-not $cs.InitialCatalog.StartsWith($entry[1],[StringComparison]::Ordinal)) -or ($cs.InitialCatalog -match 'Tests_|Browser_')
        $unsafe=$unsafe -or (($entry[0] -eq 'CoreConnection') -and ($cs.InitialCatalog -match '^CommerceFlow(Distributed|Inventory|Payments|Notifications)'))
        if($unsafe){throw 'This workflow requires owned non-test Atomic/Notifications LocalDB databases. It will not switch an existing dataset.'}
    }
}
function Get-CfLocalRoleSettings($Configuration,[string]$Role){
    $s=$Configuration.Secrets;$c=$Configuration.Public
    $settings=@{ASPNETCORE_ENVIRONMENT='Development';DOTNET_ENVIRONMENT='Development';Observability__Enabled='true';Notifications__CommerceEnabled='true';DOTNET_CLI_HOME=(Join-Path $c.Workspace '.local');NUGET_PACKAGES=(Join-Path $c.Workspace '.local/packages')}
    switch($Role){
        'API'{
            $settings+=@{Commerce__ProcessingProfile='Atomic';ConnectionStrings__CommerceFlow=$c.CoreConnection;Jwt__SigningKey=$s.Jwt;Jwt__Issuer=$c.Issuer;Jwt__Audience=$c.Audience;Cache__Mode='Redis';Cache__KeyNamespace='windows-local-atomic';ConnectionStrings__Redis=('127.0.0.1:18879,user=cf_cache,password='+$s.RedisPassword);Notifications__DeliveryProfile='Remote';Notifications__BaseUrl='https://localhost:7244/';Notifications__SigningKey=$s.Delivery;Resilience__ReadPoliciesEnabled='true'}
        }
        'Web'{$settings+=@{Commerce__ProcessingProfile='Atomic';CommerceApi__BaseUrl='https://localhost:7233/';Notifications__HintSigningKey=$s.Hint}}
        'Notifications.Worker'{$settings+=@{ConnectionStrings__Notifications=$c.NotificationConnection;Notifications__SigningKey=$s.Delivery;Notifications__HintSigningKey=$s.Hint;Notifications__HintBaseUrl='https://localhost:7171/'}}
        'Gateway'{$settings+=@{Gateway__WebBaseUrl='https://localhost:7171/';Gateway__ApiBaseUrl='https://localhost:7233/';Gateway__PublicHosts='localhost';Jwt__SigningKey=$s.Jwt;Jwt__Issuer=$c.Issuer;Jwt__Audience=$c.Audience}}
    }
    if($Role -in @('API','Web')){$settings+=@{GatewayForwarding__Enabled='true';GatewayForwarding__KnownProxy='127.0.0.1;::1';GatewayForwarding__AllowedHosts='localhost'}}
    return $settings
}
function Get-CfLocalInfrastructureSettings($Configuration){
    return @{CF_RABBIT_USER=$Configuration.Secrets.RabbitUser;CF_RABBIT_PASSWORD=$Configuration.Secrets.RabbitPassword;CF_REDIS_PASSWORD=$Configuration.Secrets.RedisPassword;CF_RABBIT_IMAGE='rabbitmq:4.3.7-management';CF_REDIS_IMAGE='redis:8.10.3'}
}
function Assert-CfLocalInfrastructure {
    $volume=Invoke-CfLocalDocker @('volume','inspect','commerceflow-development_broker-data')
    if($volume.ExitCode -eq 0){
        $existing=@($volume.Output|ConvertFrom-Json)[0]
        if($existing.Labels.'com.docker.compose.project' -cne 'commerceflow-development' -or $existing.Labels.'com.docker.compose.volume' -cne 'broker-data'){throw 'Persistent broker volume ownership mismatch; no infrastructure changes made.'}
    }elseif($volume.Output -notmatch 'No such volume'){throw 'Cannot establish broker volume ownership.'}
    [void](Get-CfLocalContainer 'commerceflow-development-rabbitmq-1' 'rabbitmq')
    [void](Get-CfLocalContainer 'commerceflow-development-redis-1' 'redis')
    $members=Invoke-CfLocalDocker @('ps','-a','--filter','label=com.docker.compose.project=commerceflow-development','--format','{{.Names}}')
    if($members.ExitCode -ne 0){throw 'Cannot verify development infrastructure ownership.'}
    foreach($name in $members.Output -split "`n"|Where-Object {$_}){if($name -cnotin @('commerceflow-development-rabbitmq-1','commerceflow-development-redis-1')){throw 'Unexpected container in development project; refusing infrastructure changes.'}}
}
function Invoke-CfLocalCompose([string]$Root,[string[]]$Operation){
    Assert-CfLocalInfrastructure
    & docker compose -p commerceflow-development -f (Join-Path $Root 'infra/rabbitmq/compose.yml') -f (Join-Path $Root 'infra/redis/compose.yml') @Operation
    if($LASTEXITCODE -ne 0){throw 'Development Compose operation failed; no volume reset is attempted.'}
}
function Wait-CfLocalHttp([string]$Url){
    $deadline=[DateTimeOffset]::UtcNow.AddSeconds(45)
    do{
        try{$response=Invoke-WebRequest $Url -UseBasicParsing -MaximumRedirection 0 -TimeoutSec 3;if($response.StatusCode -eq 200){return}}
        catch{}
        if([DateTimeOffset]::UtcNow -ge $deadline){throw ('Local readiness failed for '+$Url+'; inspect private service logs.')}
        Start-Sleep -Milliseconds 300
    }while($true)
}
function Test-CfLocalProcessIdentity($Record,[string]$Root,$Observation){
    $allowed=@('API','Web','Gateway','Notifications.Worker')
    if($Record.Role -cnotin $allowed){return $false}
    $expected=Join-Path $Root ('src/CommerceFlow.'+$Record.Role+'/bin/Debug/net10.0/CommerceFlow.'+$Record.Role+'.dll')
    return $Record.Dll -ceq $expected -and $Observation.StartUtc -ceq $Record.StartUtc -and $Observation.Name -ceq 'dotnet' -and $Observation.CommandLine.Contains($expected)
}
function Stop-CfLocalApplications($State,[string]$Root){
    if($State.Workspace -cne $Root -or $State.Version -ne 1){throw 'Runtime state belongs to another workspace.'}
    $records=@($State.Applications);[Array]::Reverse($records)
    foreach($record in $records){
        $process=Get-Process -Id $record.Id -ErrorAction SilentlyContinue
        if(-not $process){continue}
        try{
            [void]$process.Handle
            $command=(Get-CimInstance Win32_Process -Filter ('ProcessId='+[int]$record.Id)).CommandLine
            $observation=@{Name=$process.ProcessName;StartUtc=$process.StartTime.ToUniversalTime().ToString('O');CommandLine=[string]$command}
            if(-not(Test-CfLocalProcessIdentity $record $Root $observation)){throw 'Recorded PID no longer identifies the owned application; no process was stopped.'}
            if(-not $process.HasExited){$process.Kill();if(-not $process.WaitForExit(10000)){throw 'Owned application did not stop.'}}
        }finally{$process.Dispose()}
    }
}
function New-CfLocalReadinessToken([string]$SigningKey){
    # Operator machine-to-machine read-only readiness scope; never a customer/admin session.
    function Encode-LocalJwt([byte[]]$Bytes){return [Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+','-').Replace('/','_')}
    $now=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $header=Encode-LocalJwt ([Text.Encoding]::UTF8.GetBytes('{"alg":"HS256","typ":"JWT"}'))
    $payload=@{iss='CommerceFlow.ServiceClients';aud='CommerceFlow.Notifications';sub='commerce-api';scope='delivery.read';iat=$now;nbf=($now-1);exp=($now+60)}|ConvertTo-Json -Compress
    $inputText=$header+'.'+(Encode-LocalJwt ([Text.Encoding]::UTF8.GetBytes($payload)))
    $hmac=New-Object Security.Cryptography.HMACSHA256
    try{$hmac.Key=[Convert]::FromBase64String($SigningKey);return $inputText+'.'+(Encode-LocalJwt ($hmac.ComputeHash([Text.Encoding]::ASCII.GetBytes($inputText))))}
    finally{$hmac.Dispose()}
}
function Test-CfLocalNotificationReadiness($Configuration){
    $token=New-CfLocalReadinessToken $Configuration.Secrets.Delivery
    try{
        $response=Invoke-WebRequest 'https://localhost:7244/health/ready' -UseBasicParsing -TimeoutSec 5 -MaximumRedirection 0 -Headers @{Authorization=('Bearer '+$token)}
        if($response.StatusCode -ne 200 -or ($response.Content|ConvertFrom-Json).status -cne 'ready'){throw 'Notifications SQL readiness failed.'}
    }finally{$token=$null}
}
function Test-CfLocalInfrastructure($Configuration){
    $rabbit=Get-CfLocalContainer 'commerceflow-development-rabbitmq-1' 'rabbitmq'
    $redis=Get-CfLocalContainer 'commerceflow-development-redis-1' 'redis'
    if(-not $rabbit -or -not $redis){throw 'Owned infrastructure is missing. Run -Action Setup.'}
    foreach($container in @($rabbit,$redis)){
        if($container.State.Status -cne 'running' -or $container.State.Health.Status -cne 'healthy'){throw 'Owned infrastructure is not healthy.'}
    }
    if((Get-CfLocalContainerSetting $rabbit 'RABBITMQ_DEFAULT_USER') -cne $Configuration.Secrets.RabbitUser -or (Get-CfLocalContainerSetting $rabbit 'RABBITMQ_DEFAULT_PASS') -cne $Configuration.Secrets.RabbitPassword -or (Get-CfLocalContainerSetting $redis 'CF_REDIS_PASSWORD') -cne $Configuration.Secrets.RedisPassword){throw 'Existing infrastructure credentials differ from private profile; no recreation/reset attempted.'}
    $pair=$Configuration.Secrets.RabbitUser+':'+$Configuration.Secrets.RabbitPassword
    $basic=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($pair))
    try{
        $response=Invoke-WebRequest 'http://127.0.0.1:18873/api/overview' -UseBasicParsing -TimeoutSec 5 -Headers @{Authorization=('Basic '+$basic)}
        if($response.StatusCode -ne 200 -or -not ($response.Content|ConvertFrom-Json).rabbitmq_version){throw 'Broker management connectivity failed.'}
    }finally{$pair=$null;$basic=$null}
}
function Get-CfLocalPortListeners([int[]]$Ports){
    # IPGlobalProperties avoids a dependency on privileged CIM/WMI queries in Windows PowerShell 5.1.
    try{$listeners=@([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()|Where-Object {$_.Port -in $Ports})}
    catch{throw 'Cannot determine TCP listener availability; refusing to start any application.'}
    if($listeners.Count -eq 0){return}
    $native=Get-Command netstat.exe -ErrorAction SilentlyContinue
    $rows=@()
    if($native){$rows=@(& $native.Source -ano 2>$null);if($LASTEXITCODE -ne 0){$rows=@()}}
    foreach($listener in $listeners){
        $processId=$null
        foreach($row in $rows){
            if($row -match '^\s*TCP\s+(?<endpoint>\S+)\s+\S+\s+LISTENING\s+(?<owner>\d+)\s*$'){
                if($Matches.endpoint -ceq $listener.ToString()){$processId=[int]$Matches.owner;break}
            }
        }
        $name='unavailable'
        if($null -ne $processId){$owner=Get-Process -Id $processId -ErrorAction SilentlyContinue;if($owner){$name=$owner.ProcessName;$owner.Dispose()}}
        [pscustomobject]@{Address=$listener.Address.ToString();Port=$listener.Port;OwningProcess=$processId;ProcessName=$name}
    }
}
function Assert-CfLocalPortsFree([int[]]$Ports){
    $occupied=@(Get-CfLocalPortListeners $Ports)
    if($occupied.Count -gt 0){
        $details=@($occupied|ForEach-Object {"$($_.Address):$($_.Port) PID=$($_.OwningProcess) process=$($_.ProcessName)"}) -join '; '
        throw ('Required application port occupied: '+$details+'. No process was stopped and no port was taken over. Inspect the owner or choose another local port.')
    }
}
