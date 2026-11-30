. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
# Shared Phase 9 fixture helpers. No secrets are passed as process arguments.
function Start-P9Host([string]$Project,[string]$Url,[string]$Report,[hashtable]$Settings,[string]$Root) {
    $saved=@{}
    foreach($entry in Get-ChildItem Env:){
        if($entry.Name -match '^(CF_|ConnectionStrings__|Services__|Jwt__|RabbitMQ__|Notifications__|CommerceFlowAdmin__|CommerceApi__|Gateway__|GatewayForwarding__|Cache__|Observability__|OTEL_)'){
            $saved[$entry.Name]=$entry.Value;[Environment]::SetEnvironmentVariable($entry.Name,$null)
        }
    }
    foreach($name in $Settings.Keys){if(-not $saved.ContainsKey($name)){$saved[$name]=[Environment]::GetEnvironmentVariable($name)};[Environment]::SetEnvironmentVariable($name,[string]$Settings[$name])}
    try{
        $folder=if($Project -eq 'CommerceFlow.TelemetryProbe'){'tools'}else{'src'}
        $dll=Join-Path $Root "$folder/$Project/bin/Debug/net10.0/$Project.dll"
        if(-not(Test-Path -LiteralPath $dll)){throw "Host assembly missing: $Project"}
        Start-Process -FilePath 'dotnet' -ArgumentList @(('"'+$dll+'"'),'--urls',$Url,'--environment','Development','--Logging:EventLog:LogLevel:Default','None') -WorkingDirectory (Split-Path $dll -Parent) -PassThru @p10Window -RedirectStandardOutput ($Report+'.log') -RedirectStandardError ($Report+'.error.log')
    }finally{foreach($name in $saved.Keys){[Environment]::SetEnvironmentVariable($name,$saved[$name])}}
}
function Remove-P9OwnedRedis([string]$Root,[string]$Project,[string]$RunId,[string]$ReportDirectory) {
    $result=@{Passed=$false;Project=$Project;Events=@();RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}
    try{
        if($RunId -notmatch '^[a-f0-9]{32}$' -or $Project -cne ('cfphase9-'+$RunId)){throw 'Unsafe Redis fixture identity.'}
        $container=$Project+'-redis-1'
        # Avoid embedded quoted map keys: Windows PowerShell 5.1 strips those
        # quotes when marshalling native Docker arguments. Parse structured JSON.
        $inspect=Invoke-P8DockerCleanupCommand -Arguments @('inspect','--format','{{json .Config.Labels}}',$container)
        if($inspect.ExitCode -eq 0){
            $labels=$inspect.Output|ConvertFrom-Json
            if($labels.'com.docker.compose.project' -cne $Project -or $labels.'com.docker.compose.service' -cne 'redis'){throw 'Redis container owner mismatch.'}
            $state=Invoke-P8DockerCleanupCommand -Arguments @('inspect','--format','{{json .State}}',$container)
            if($state.ExitCode -ne 0){throw ('Redis state inspection failed: '+$state.Output)}
            $observed=$state.Output|ConvertFrom-Json
            if($observed.Running -eq $true -and $observed.Paused -eq $true){
                $unpause=Invoke-P8DockerCleanupCommand -Arguments @('unpause',$container)
                if($unpause.ExitCode -ne 0){
                    $fresh=Invoke-P8DockerCleanupCommand -Arguments @('inspect','--format','{{json .State}}',$container)
                    if($fresh.ExitCode -ne 0 -or ($fresh.Output|ConvertFrom-Json).Paused -eq $true){throw 'Could not unpause the owned Redis container.'}
                }
            }
        }elseif($inspect.Output -notmatch 'No such (object|container)'){throw ('Redis inspection failed; ownership cannot be verified: '+$inspect.Output)}
        $members=Invoke-P8DockerCleanupCommand -Arguments @('ps','-a','--filter',('label=com.docker.compose.project='+$Project),'--format','{{.Names}}')
        if($members.ExitCode -ne 0){throw 'Redis project members cannot be verified.'}
        $unexpected=@($members.Output -split "`r?`n"|Where-Object {$_ -and $_ -cne $container})
        if($unexpected.Count){throw 'Unexpected container in fixture project; refusing cleanup.'}
        $logs=Invoke-P8DockerCleanupCommand -Arguments @('compose','-p',$Project,'-f',(Join-Path $Root 'infra/redis/compose.yml'),'logs','--no-color')
        if($logs.ExitCode -eq 0){$logs.Output|Set-Content (Join-Path $ReportDirectory 'redis.log') -Encoding UTF8}
        $down=Invoke-P8DockerCleanupCommand -Arguments @('compose','-p',$Project,'-f',(Join-Path $Root 'infra/redis/compose.yml'),'down','--volumes')
        $down.Output|Set-Content (Join-Path $ReportDirectory 'redis-cleanup.log') -Encoding UTF8
        if($down.ExitCode -ne 0){throw 'Redis fixture cleanup failed.'}
        $remaining=Invoke-P8DockerCleanupCommand -Arguments @('ps','-a','--filter',('label=com.docker.compose.project='+$Project),'--format','{{.ID}}')
        $volumes=Invoke-P8DockerCleanupCommand -Arguments @('volume','ls','--filter',('label=com.docker.compose.project='+$Project),'--format','{{.Name}}')
        if($remaining.ExitCode -ne 0 -or $volumes.ExitCode -ne 0 -or -not [string]::IsNullOrWhiteSpace($remaining.Output) -or -not [string]::IsNullOrWhiteSpace($volumes.Output)){throw 'Redis fixture resources remain or cleanup could not be verified.'}
        $result.Passed=$true
    }catch{$result.Events+=$_.Exception.Message}
    $result|ConvertTo-Json -Depth 4|Set-Content (Join-Path $ReportDirectory 'redis-cleanup.json') -Encoding UTF8
    return $result
}

function Remove-P9FailedRedisFixtures([string]$Root,[string]$CurrentRunId) {
    $phase=Join-Path $Root 'artifacts/phase9'
    foreach($directory in Get-ChildItem -LiteralPath $phase -Directory -Filter 'acceptance-*'){
        $failurePath=Join-Path $directory.FullName 'failed-attempt.json';$fixturePath=Join-Path $directory.FullName 'redis-fixture.json'
        if(-not(Test-Path $failurePath) -or -not(Test-Path $fixturePath)){continue}
        $failure=Get-Content $failurePath -Raw|ConvertFrom-Json;$id=[string]$failure.RunId
        if($id -eq $CurrentRunId -or $id -notmatch '^[a-f0-9]{32}$' -or $directory.Name -cne ('acceptance-'+$id)){continue}
        $fixture=Get-Content $fixturePath -Raw|ConvertFrom-Json
        if($fixture.Project -cne ('cfphase9-'+$id)){throw 'Recorded Redis fixture owner is inconsistent.'}
        $oldCleanup=Join-Path $directory.FullName 'redis-cleanup.json'
        if(Test-Path $oldCleanup){$state=Get-Content $oldCleanup -Raw|ConvertFrom-Json;if($state.Passed -eq $true){continue}}
        $cleanup=Remove-P9OwnedRedis -Root $Root -Project $fixture.Project -RunId $id -ReportDirectory $directory.FullName
        if(-not $cleanup.Passed){throw 'Could not recover cleanup of an explicitly recorded failed Redis fixture.'}
    }
}
