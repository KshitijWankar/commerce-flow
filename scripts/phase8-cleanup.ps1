# Cleanup is deliberately separate from native-command error promotion: a Docker
# diagnostic must never replace the original build/test exception in finally.
function Invoke-P8DockerCleanupCommand([string[]]$Arguments) {
    $ErrorActionPreference='Continue'
    $PSNativeCommandUseErrorActionPreference=$false
    $output=@(& docker @Arguments 2>&1)
    [pscustomobject]@{ExitCode=$LASTEXITCODE;Output=($output|ForEach-Object {$_.ToString()}) -join [Environment]::NewLine}
}
function Remove-P8OwnedBroker([string]$Root,[string]$Project,[string]$RunId,[string]$ReportDirectory) {
    $result=@{Passed=$false;Project=$Project;ContainerState='Unknown';Unpaused=$false;Events=@();RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}
    try {
        if($RunId -notmatch '^[a-f0-9]{32}$' -or $Project -cne ('cfphase8-'+$RunId)){throw 'Refusing cleanup outside the uniquely generated project.'}
        $container=$Project+'-rabbitmq-1'
        $state=Invoke-P8DockerCleanupCommand -Arguments @('inspect','--format','{{json .State}}',$container)
        if($state.ExitCode -eq 0){
            $labels=Invoke-P8DockerCleanupCommand -Arguments @('inspect','--format','{{json .Config.Labels}}',$container)
            if($labels.ExitCode -ne 0){throw 'Cannot verify the generated container owner label.'}
            $owner=($labels.Output|ConvertFrom-Json).'com.docker.compose.project'
            if($owner -cne $Project){throw 'Refusing cleanup of a container with a different Compose owner.'}
            $observed=$state.Output|ConvertFrom-Json;$result.ContainerState=$observed.Status
            if($observed.Running -eq $true -and $observed.Paused -eq $true){
                $unpause=Invoke-P8DockerCleanupCommand -Arguments @('unpause',$container)
                if($unpause.ExitCode -eq 0){$result.Unpaused=$true}
                else{
                    # A concurrent unpause/stop is benign only if a fresh state
                    # inspection proves that the container is no longer paused.
                    $fresh=Invoke-P8DockerCleanupCommand -Arguments @('inspect','--format','{{json .State}}',$container)
                    if($fresh.ExitCode -ne 0 -or ($fresh.Output|ConvertFrom-Json).Paused -eq $true){$result.Events+='Unpause failed; Compose cleanup will still be attempted.'}
                }
            }
        }elseif($state.Output -match 'No such (object|container)'){$result.ContainerState='Absent'}
        else{throw ('Cannot inspect the generated broker: '+$state.Output)}
        $compose=@('compose','-p',$Project,'-f',(Join-Path $Root 'infra/rabbitmq/compose.yml'))
        $logs=Invoke-P8DockerCleanupCommand -Arguments ($compose+@('logs','--no-color'))
        if($logs.ExitCode -eq 0){[IO.File]::WriteAllText((Join-Path $ReportDirectory 'broker.log'),$logs.Output)}
        else{$result.Events+='Broker logs unavailable.'}
        $down=Invoke-P8DockerCleanupCommand -Arguments ($compose+@('down','--volumes','--remove-orphans'))
        [IO.File]::WriteAllText((Join-Path $ReportDirectory 'broker-cleanup.log'),$down.Output)
        if($down.ExitCode -ne 0){throw ('Generated Compose project cleanup failed: '+$down.Output)}
        $containers=Invoke-P8DockerCleanupCommand -Arguments @('ps','-a','--filter',('label=com.docker.compose.project='+$Project),'--format','{{.ID}}')
        $volumes=Invoke-P8DockerCleanupCommand -Arguments @('volume','ls','--filter',('label=com.docker.compose.project='+$Project),'--format','{{.Name}}')
        if($containers.ExitCode -ne 0 -or $volumes.ExitCode -ne 0 -or -not [string]::IsNullOrWhiteSpace($containers.Output) -or -not [string]::IsNullOrWhiteSpace($volumes.Output)){
            throw 'Generated containers or volumes remain, or their removal could not be verified.'
        }
        $result.Passed=$true
    }catch{$result.Events+=$_.Exception.Message}
    try{$result|ConvertTo-Json -Depth 5|Set-Content (Join-Path $ReportDirectory 'cleanup.json') -Encoding UTF8}
    catch{$result.Passed=$false;$result.Events+='Could not persist cleanup evidence.'}
    return $result
}

function Remove-P8FailedBrokerFixtures([string]$Root,[string]$CurrentRunId) {
    # Recover leftovers only from recorded failed acceptance runs. Never adopt
    # an operator broker or a still-running verification without failure evidence.
    $phase=Join-Path $Root 'artifacts/phase8'
    foreach($directory in Get-ChildItem -LiteralPath $phase -Directory -Filter 'acceptance-*'){
        $failurePath=Join-Path $directory.FullName 'failed-attempt.json'
        $fixturePath=Join-Path $directory.FullName 'broker-fixture.json'
        if(-not(Test-Path -LiteralPath $failurePath) -or -not(Test-Path -LiteralPath $fixturePath)){continue}
        $failure=Get-Content -LiteralPath $failurePath -Raw|ConvertFrom-Json
        if($failure.Phase8Complete -ne $false){continue}
        $id=[string]$failure.RunId
        if($id -eq $CurrentRunId -or $id -notmatch '^[a-f0-9]{32}$' -or $directory.Name -cne ('acceptance-'+$id)){continue}
        $fixture=Get-Content -LiteralPath $fixturePath -Raw|ConvertFrom-Json
        if($fixture.Project -cne ('cfphase8-'+$id)){throw 'Recorded failed broker fixture has inconsistent ownership evidence.'}
        $cleanupPath=Join-Path $directory.FullName 'cleanup.json'
        if(Test-Path -LiteralPath $cleanupPath){$prior=Get-Content -LiteralPath $cleanupPath -Raw|ConvertFrom-Json;if($prior.Passed -eq $true){continue}}
        $cleanup=Remove-P8OwnedBroker -Root $Root -Project $fixture.Project -RunId $id -ReportDirectory $directory.FullName
        if(-not $cleanup.Passed){throw ('Could not clean the recorded failed test broker '+$fixture.Project+'; inspect its cleanup.json.')}
        Write-Output ('Cleaned recorded failed broker fixture: '+$fixture.Project)
    }
}
