#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Setup','Start','Stop','Status')][string]$Action='Status',
    [switch]$ProvisionAdministrator
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'local-development-helpers.ps1')
$root=Split-Path $PSScriptRoot -Parent
$private=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'CommerceFlow/WindowsDevelopment'
$statePath=Join-Path $private 'active.json'
$stopPath=Join-Path $private 'stop.json'
if($ProvisionAdministrator -and $Action -ne 'Setup'){throw 'Administrator provisioning requires -Action Setup.'}
if($env:NODE_TLS_REJECT_UNAUTHORIZED -eq '0'){throw 'Remove the global TLS validation bypass before startup.'}
Set-CfLocalPrivateDirectory $private

function Invoke-LocalDotnet([string[]]$Arguments){
    & dotnet @Arguments
    if($LASTEXITCODE -ne 0){throw 'Local dotnet operation failed; startup stopped.'}
}
function Read-LocalState {
    if(-not(Test-Path -LiteralPath $statePath)){return $null}
    $value=Get-Content -LiteralPath $statePath -Raw|ConvertFrom-Json
    if($value.Version -ne 1 -or $value.Workspace -cne $root){throw 'Runtime manifest belongs to another workspace.'}
    return $value
}
function Assert-LocalPorts {
    Assert-CfLocalPortsFree @(7233,7171,7244,7350)
}
function Test-LocalDatabases($Configuration){
    foreach($name in @('CoreConnection','NotificationConnection')){
        $options=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($Configuration.Public.$name)
        Write-Host ('Checking '+$name+' with System.Data.SqlClient (Encrypt='+$options.Encrypt+').')
        $connection=New-Object System.Data.SqlClient.SqlConnection($Configuration.Public.$name)
        try{$connection.Open();$command=$connection.CreateCommand();$command.CommandText='SELECT 1';if($command.ExecuteScalar() -ne 1){throw 'Unexpected SQL probe result.'};$command.Dispose()}
        finally{$connection.Dispose()}
    }
}
function Start-LocalApplication($Configuration,[string]$Role,[int]$Port){
    $folder=Join-Path $root ('src/CommerceFlow.'+$Role)
    $dll=Join-Path $folder ('bin/Debug/net10.0/CommerceFlow.'+$Role+'.dll')
    if(-not(Test-Path -LiteralPath $dll)){throw 'Build missing. Run -Action Setup first.'}
    $settings=Get-CfLocalRoleSettings $Configuration $Role
    $process=Invoke-CfLocalEnvironment $settings {
        Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList @(('"'+$dll+'"'),'--urls',('https://localhost:'+$Port)) -WorkingDirectory $folder -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $private ($Role+'.out.log')) -RedirectStandardError (Join-Path $private ($Role+'.error.log'))
    }
    [void]$process.Handle
    $record=[pscustomobject]@{Role=$Role;Id=$process.Id;StartUtc=$process.StartTime.ToUniversalTime().ToString('O');Dll=$dll}
    $process.Dispose()
    return $record
}

Push-Location $root
try{
    $state=Read-LocalState
    if($Action -eq 'Stop'){
        if(-not $state){Write-Host 'No recorded local application session. Nothing stopped.';return}
        $supervisor=Get-Process -Id $state.SupervisorId -ErrorAction SilentlyContinue
        if($supervisor -and $supervisor.StartTime.ToUniversalTime().ToString('O') -ceq $state.SupervisorStartUtc){
            @{SessionId=$state.SessionId}|ConvertTo-Json|Set-Content -LiteralPath $stopPath -Encoding UTF8
            $deadline=[DateTimeOffset]::UtcNow.AddSeconds(30)
            while((Test-Path -LiteralPath $statePath) -and [DateTimeOffset]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 250}
            if(Test-Path -LiteralPath $statePath){throw 'Supervisor did not finish shutdown. Inspect the startup console and private logs; no unrelated process was stopped.'}
            Write-Host 'Application session and owned Compose services stopped; databases and broker volume retained.'
        }else{
            Stop-CfLocalApplications $state $root
            $configuration=Get-CfLocalSettings $root $private;Assert-CfLocalConnections $configuration
            Invoke-CfLocalEnvironment (Get-CfLocalInfrastructureSettings $configuration) {Invoke-CfLocalCompose $root @('stop','redis','rabbitmq')}
            Remove-Item -LiteralPath $statePath
            Write-Host 'Recorded application session stopped; databases and Docker volume retained.'
        }
        return
    }
    if($Action -eq 'Status'){
        if(-not(Test-Path -LiteralPath (Join-Path $private 'settings.clixml'))){Write-Host 'Not configured. Run -Action Setup -ProvisionAdministrator.';return}
        $configuration=Get-CfLocalSettings $root $private;Assert-CfLocalConnections $configuration
        Test-LocalDatabases $configuration
        Test-CfLocalInfrastructure $configuration
        Invoke-CfLocalEnvironment (Get-CfLocalInfrastructureSettings $configuration) {Invoke-CfLocalCompose $root @('ps')}
        foreach($url in @('https://localhost:7244/health/live','https://localhost:7233/health/live','https://localhost:7171/','https://localhost:7350/health/live','https://localhost:7350/api/v1/catalog/products')){Wait-CfLocalHttp $url;Write-Host ('Healthy: '+$url)}
        Test-CfLocalNotificationReadiness $configuration
        Write-Host 'SQL connectivity, Notifications SQL readiness and gateway catalog path passed. Open https://localhost:7350/'
        return
    }
    if($state){throw 'A recorded session exists. Use -Action Status or -Action Stop before setup/start.'}
    Assert-LocalPorts
    & SqlLocalDB start MSSQLLocalDB
    if($LASTEXITCODE -ne 0){throw 'LocalDB could not start. Run this script in ordinary PowerShell as your normal Windows user.'}
    $configuration=Get-CfLocalSettings $root $private;Assert-CfLocalConnections $configuration
    Invoke-LocalDotnet @('dev-certs','https','--trust')
    if($Action -eq 'Setup'){
        $buildSettings=@{DOTNET_CLI_HOME=(Join-Path $root '.local');NUGET_PACKAGES=(Join-Path $root '.local/packages')}
        Invoke-CfLocalEnvironment $buildSettings {
            Invoke-LocalDotnet @('restore','CommerceFlow.sln')
            Invoke-LocalDotnet @('tool','restore')
            & (Join-Path $root 'scripts/prepare-web-assets.ps1')
            if(-not $?){throw 'Browser asset preparation failed.'}
            & npm.cmd audit --prefix src/CommerceFlow.Web
            if($LASTEXITCODE -ne 0){throw 'Web dependency audit failed.'}
            Invoke-LocalDotnet @('build','CommerceFlow.sln','--no-restore','-m:1')
        }
    }
    Invoke-CfLocalEnvironment (Get-CfLocalInfrastructureSettings $configuration) {Invoke-CfLocalCompose $root @('up','-d','--no-recreate','--wait','--wait-timeout','90')}
    Test-CfLocalInfrastructure $configuration
    if($Action -eq 'Setup'){
        Invoke-CfLocalEnvironment (Get-CfLocalRoleSettings $configuration 'Notifications.Worker') {
            Invoke-LocalDotnet @('ef','database','update','--no-build','--project','src/CommerceFlow.Notifications.Infrastructure','--startup-project','src/CommerceFlow.Notifications.Worker','--context','NotificationDbContext')
        }
        $settings=Get-CfLocalRoleSettings $configuration 'API'
        Invoke-CfLocalEnvironment $settings {
            Invoke-LocalDotnet @('ef','database','update','--no-build','--project','src/CommerceFlow.Infrastructure','--startup-project','src/CommerceFlow.API','--context','CommerceFlowDbContext')
        }
        $arguments=@('run','--project','src/CommerceFlow.API','--no-build','--no-launch-profile','--','--seed=true')
        if($ProvisionAdministrator){
            $settings.CommerceFlowAdmin__Email=Read-Host 'Development administrator email'
            $password=Read-Host 'Administrator password (existing account: supply its current password)' -AsSecureString
            try{$settings.CommerceFlowAdmin__Password=ConvertFrom-CfLocalSecure $password}finally{$password.Dispose()}
            $arguments+='--provision-admin=true'
        }
        try{Invoke-CfLocalEnvironment $settings {Invoke-LocalDotnet $arguments}}
        finally{[void]$settings.Remove('CommerceFlowAdmin__Password')}
        Test-LocalDatabases $configuration
        Write-Host 'Setup finished. Existing database contents and broker volume retained. Run -Action Start.'
        return
    }
    Test-LocalDatabases $configuration
    $self=Get-Process -Id $PID
    $state=[pscustomobject]@{Version=1;Workspace=$root;SessionId=[Guid]::NewGuid().ToString('N');SupervisorId=$PID;SupervisorStartUtc=$self.StartTime.ToUniversalTime().ToString('O');Applications=@()}
    $self.Dispose()
    $primaryFailure=$null
    try{
        foreach($entry in @(@('Notifications.Worker',7244),@('API',7233),@('Web',7171),@('Gateway',7350))){
            $state.Applications+=Start-LocalApplication $configuration $entry[0] $entry[1]
            $state|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $statePath -Encoding UTF8
            $path=if($entry[0] -eq 'Web'){'/'}else{'/health/live'}
            Wait-CfLocalHttp ('https://localhost:'+$entry[1]+$path)
        }
        Wait-CfLocalHttp 'https://localhost:7350/api/v1/catalog/products'
        Test-CfLocalNotificationReadiness $configuration
        Write-Host 'CommerceFlow Atomic ready: https://localhost:7350/'
        Write-Host 'Keep this console open. Use -Action Stop in another PowerShell window, or Ctrl+C here.'
        while($true){
            if(Test-Path -LiteralPath $stopPath){$request=Get-Content -LiteralPath $stopPath -Raw|ConvertFrom-Json;if($request.SessionId -ceq $state.SessionId){break}}
            foreach($record in $state.Applications){if(-not(Get-Process -Id $record.Id -ErrorAction SilentlyContinue)){throw ('Local '+$record.Role+' exited. Inspect private logs and restart.') }}
            Start-Sleep -Milliseconds 500
        }
    }catch{$primaryFailure=$_;throw}
    finally{
      try{
        Stop-CfLocalApplications $state $root
        Invoke-CfLocalEnvironment (Get-CfLocalInfrastructureSettings $configuration) {Invoke-CfLocalCompose $root @('stop','redis','rabbitmq')}
        if(Test-Path -LiteralPath $statePath){Remove-Item -LiteralPath $statePath}
        if(Test-Path -LiteralPath $stopPath){Remove-Item -LiteralPath $stopPath}
      }catch{if($primaryFailure){Write-Warning 'Shutdown also failed; original startup failure retained. Use -Action Stop after inspecting private logs.'}else{throw}}
    }
}finally{Pop-Location}
