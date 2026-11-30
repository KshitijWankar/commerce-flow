$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/local-development-helpers.ps1')
$count=0
function Check([bool]$Condition,[string]$Message){if(-not $Condition){throw $Message};$script:count++}
foreach($file in @('local-development.ps1','local-development-helpers.ps1')){
    $errors=$null;$parsed=[Management.Automation.Language.Parser]::ParseFile((Join-Path $root ('scripts/'+$file)),[ref]$null,[ref]$errors)
    Check ($errors.Count -eq 0) ('Parse errors in '+$file)
    if($file -eq 'local-development.ps1'){
        Check ($null -ne $parsed.ParamBlock) 'The launcher must have a real param block, not a parsed command named param'
        $launcher=$parsed
    }
}
# Binding the actual parameter AST requires no live SQL/Docker or credential writes.
$probe=[scriptblock]::Create('[CmdletBinding()]'+[Environment]::NewLine+$launcher.ParamBlock.Extent.Text+[Environment]::NewLine+'[pscustomobject]@{Action=$Action;Provision=[bool]$ProvisionAdministrator}')
foreach($choice in @('Setup','Start','Status','Stop')){
    $binding=& $probe -Action $choice
    Check ($binding.Action -ceq $choice -and -not $binding.Provision) ('Parameter binding failed for '+$choice)
}
$binding=& $probe -Action Setup -ProvisionAdministrator
Check ($binding.Action -ceq 'Setup' -and $binding.Provision) 'Setup administrator switch binding failed'
$binding=& $probe
Check ($binding.Action -ceq 'Status' -and -not $binding.Provision) 'Default binding must be Status'
$rejected=$false;try{& $probe -Action InvalidOperation}catch{$rejected=$_.FullyQualifiedErrorId -like '*ParameterArgumentValidationError*'}
Check $rejected 'Invalid Action must still fail ValidateSet'
# A caller variable with the same name must not alter the script parameter value.
& { $Action='caller-only';$result=& $probe -Action Setup;Check ($result.Action -ceq 'Setup' -and $Action -ceq 'caller-only') 'Caller Action variable affected binding' }
$bytes=[IO.File]::ReadAllBytes((Join-Path $root 'scripts/local-development.ps1'))
Check ([BitConverter]::ToString($bytes[0..2]) -ceq 'EF-BB-BF' -and $bytes[3] -eq 35) 'Exactly one UTF-8 BOM followed by #requires is required'
$profile=Get-Content (Join-Path $root 'src/CommerceFlow.Gateway/Properties/launchSettings.json') -Raw|ConvertFrom-Json
Check ($profile.profiles.https.applicationUrl -ceq 'https://localhost:7350') 'Development Gateway profile uses the wrong port'
Check (-not $launcher.Extent.Text.Contains('7250') -and $launcher.Extent.Text.Contains("@('Gateway',7350)")) 'Launcher retains the conflicted port or lacks the new binding'
# Real occupied ephemeral socket: preflight must report its owner and leave it running.
$listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,0)
try{
    $listener.Start();$port=$listener.LocalEndpoint.Port
    $owner=@(Get-CfLocalPortListeners @($port))
    Check ($owner.Count -gt 0 -and $owner[0].OwningProcess -eq $PID) 'Occupied-port diagnostic did not identify this test process'
    $rejected=$false;try{Assert-CfLocalPortsFree @($port)}catch{$rejected=$_.Exception.Message.Contains('PID='+$PID)}
    Check $rejected 'Occupied port was not rejected with process metadata'
    Check ($listener.Server.IsBound) 'Port preflight changed the existing listener'
}finally{$listener.Stop()}
$c=@{Public=[pscustomobject]@{Workspace=$root;CoreConnection='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true';NotificationConnection='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true';Issuer='CommerceFlow';Audience='CommerceFlow.ApiClients'};Secrets=[pscustomobject]@{Jwt=(New-CfLocalKey);Delivery=(New-CfLocalKey);Hint=(New-CfLocalKey);RedisPassword=(New-CfLocalKey)}}
Assert-CfLocalConnections $c
foreach($bad in @('CommerceFlowDistributed','CommerceFlowInventory','CommerceFlowPayments','CommerceFlowNotifications','CommerceFlowTests_guard','CommerceFlowBrowser_guard')){
    $copy=@{Public=[pscustomobject]@{CoreConnection=('Server=(localdb)\MSSQLLocalDB;Database='+$bad+';Integrated Security=true');NotificationConnection=$c.Public.NotificationConnection}}
    $rejected=$false;try{Assert-CfLocalConnections $copy}catch{$rejected=$true}
    Check $rejected ('Unsafe dataset accepted: '+$bad)
}
$original=[Environment]::GetEnvironmentVariable('CommerceFlowAdmin__Password')
try{
    [Environment]::SetEnvironmentVariable('CommerceFlowAdmin__Password','synthetic-test-value')
    $rejected=$false
    try{Invoke-CfLocalEnvironment @{Commerce__ProcessingProfile='Atomic'} {Check ([string]::IsNullOrEmpty($env:CommerceFlowAdmin__Password)) 'Inherited admin password leaked';throw 'intentional scoped failure'}}catch{$rejected=$true}
    Check ($rejected -and $env:CommerceFlowAdmin__Password -ceq 'synthetic-test-value') 'Caller environment not restored on failure'
}finally{[Environment]::SetEnvironmentVariable('CommerceFlowAdmin__Password',$original)}
foreach($role in @('Web','Gateway','Notifications.Worker')){
    $settings=Get-CfLocalRoleSettings $c $role
    Check (-not $settings.ContainsKey('ConnectionStrings__CommerceFlow')) ('Core SQL credential leaked to '+$role)
    Check (-not $settings.ContainsKey('CommerceFlowAdmin__Password')) ('Admin credential leaked to '+$role)
}
# Both clients receive an explicit Encrypt=False only after endpoint/identity validation.
$local=[pscustomobject]@{Workspace=$root;Issuer=$c.Public.Issuer;Audience=$c.Public.Audience;CoreConnection=($c.Public.CoreConnection+';Encrypt=True;TrustServerCertificate=True;Application Name=LocalDemo');NotificationConnection=($c.Public.NotificationConnection+';Encrypt=True;TrustServerCertificate=True')}
$configuration=@{Public=$local;Secrets=$c.Secrets}
Check (Set-CfLocalDatabaseTransport $configuration) 'Legacy local profile was not corrected'
foreach($name in @('CoreConnection','NotificationConnection')){
    $parsed=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($local.$name)
    Check ($parsed.ShouldSerialize('Encrypt') -and -not $parsed.Encrypt -and $parsed.IntegratedSecurity) ('Local transport/authentication incorrect for '+$name)
}
$core=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($local.CoreConnection)
$notifications=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($local.NotificationConnection)
Check ($core.InitialCatalog -ceq 'CommerceFlow' -and $notifications.InitialCatalog -ceq 'CommerceFlowNotifications' -and $core.ApplicationName -ceq 'LocalDemo') 'Database name or unrelated SQL settings changed'
Check (-not(Set-CfLocalDatabaseTransport $configuration)) 'Correction is not idempotent'
$api=Get-CfLocalRoleSettings $configuration 'API';$worker=Get-CfLocalRoleSettings $configuration 'Notifications.Worker'
Check ($api.ConnectionStrings__CommerceFlow -ceq $local.CoreConnection -and $worker.ConnectionStrings__Notifications -ceq $local.NotificationConnection) 'Migration/provisioning/host settings differ'
$directory=Join-Path $root ('artifacts/local-development/atomic-write-contract-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($directory);$path=Join-Path $directory 'public-settings.clixml'
# Exercise Windows atomic replacement without secret serialization; DPAPI has its own real test.
Save-CfLocalSettings ([pscustomobject]@{Value='before'}) $path
Save-CfLocalSettings ([pscustomobject]@{Value='after'}) $path
Check ((Import-Clixml -LiteralPath $path).Value -ceq 'after') 'Atomic profile publication failed'
$unsafe=[pscustomobject]@{CoreConnection=($c.Public.CoreConnection+';Encrypt=True');NotificationConnection='Server=production.example;Database=CommerceFlowNotifications;Integrated Security=True;Encrypt=True;TrustServerCertificate=False'}
$before=$unsafe.CoreConnection
$rejected=$false;try{[void](Set-CfLocalDatabaseTransport @{Public=$unsafe})}catch{$rejected=$true}
Check ($rejected -and $unsafe.CoreConnection -ceq $before -and $unsafe.NotificationConnection.Contains('Encrypt=True')) 'Non-LocalDB configuration was downgraded or partially modified'
$noEncrypt=[pscustomobject]@{CoreConnection=$c.Public.CoreConnection;NotificationConnection=$c.Public.NotificationConnection}
[void](Set-CfLocalDatabaseTransport @{Public=$noEncrypt})
$parsed=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($noEncrypt.CoreConnection)
Check ($parsed.ShouldSerialize('Encrypt') -and -not $parsed.Encrypt) 'Modern SqlClient would inherit implicit encryption when the keyword is absent'
$record=[pscustomobject]@{Role='API';Dll=(Join-Path $root 'src/CommerceFlow.API/bin/Debug/net10.0/CommerceFlow.API.dll');StartUtc='2026-11-27T00:00:00Z'}
$observation=@{Name='dotnet';StartUtc=$record.StartUtc;CommandLine=('dotnet "'+$record.Dll+'"')}
Check (Test-CfLocalProcessIdentity $record $root $observation) 'Owned process rejected'
$observation.StartUtc='different-start'
Check (-not(Test-CfLocalProcessIdentity $record $root $observation)) 'Recycled PID accepted'
$observation.StartUtc=$record.StartUtc;$observation.CommandLine='dotnet unrelated.dll'
Check (-not(Test-CfLocalProcessIdentity $record $root $observation)) 'Unrelated dotnet process accepted'
$token=New-CfLocalReadinessToken $c.Secrets.Delivery
$parts=$token.Split('.');$encoded=$parts[1].Replace('-','+').Replace('_','/');$encoded=$encoded.PadRight($encoded.Length+(4-$encoded.Length%4)%4,'=')
$claims=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))|ConvertFrom-Json
Check ($claims.scope -ceq 'delivery.read' -and $claims.sub -ceq 'commerce-api' -and $claims.exp-$claims.iat -eq 60) 'Readiness token scope/lifetime incorrect'
$hmac=New-Object Security.Cryptography.HMACSHA256
try{
    $hmac.Key=[Convert]::FromBase64String($c.Secrets.Delivery)
    $expected=[Convert]::ToBase64String($hmac.ComputeHash([Text.Encoding]::ASCII.GetBytes($parts[0]+'.'+$parts[1]))).TrimEnd('=').Replace('+','-').Replace('/','_')
    Check ($expected -ceq $parts[2]) 'Readiness token signature invalid'
}finally{$hmac.Dispose()}
Write-Host ($count.ToString()+' local operations contract checks passed. No live SQL/Docker/HTTPS acceptance implied.')
