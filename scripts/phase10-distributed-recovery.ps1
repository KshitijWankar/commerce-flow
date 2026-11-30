#requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory=$true)][ValidateSet('PrepareReplay','Replay','ColdRestore')][string]$Stage,[switch]$Restored)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$environmentNames=@('DOTNET_CLI_HOME','NUGET_PACKAGES','CF_STATE','CF_PROFILE','CF_SQL_IMAGE','CF_EXPECTED_DEPLOYMENT_ID','CF_PRIVATE_SUBNET','CF_GATEWAY_IP')
$savedEnvironment=@{};foreach($name in $environmentNames){$savedEnvironment[$name]=[Environment]::GetEnvironmentVariable($name)}
Push-Location $root
try {
    $lab=Get-Content .local/phase10-distributed-current.json -Raw|ConvertFrom-Json
    if($lab.Project -cnotmatch '^commerceflow-acceptance-[a-f0-9]{32}$' -or $lab.Profile -cne 'Distributed'){throw 'Expected the owned Distributed lab.'}
    $output=Join-Path $root ('artifacts/phase10/distributed-'+$lab.RunId)
    if($Restored -and $Stage -ne 'Replay'){throw 'Restored mode is only for explicit post-restore replay.'}
    function Checked([string]$File,[string[]]$Arguments){& $File @Arguments;if($LASTEXITCODE -ne 0){throw ($File+' verification operation failed.')}}
    function Deploy([string]$Action,[string]$Project=$lab.Project){
        $options=@{Action=$Action;Profile='Distributed';Project=$Project;StateDirectory=$lab.StateDirectory}
        if($Project -ceq $lab.Project){$options.AcceptanceFixture=$true}
        & ./scripts/deploy-phase10.ps1 @options
        if(-not $?){throw ('Owned '+$Action+' failed.')}
    }
    function Snapshot([string]$Project=$lab.Project){
        $lines=@(Deploy Snapshot $Project)
        $path=[string]($lines|Select-Object -Last 1)
        if(-not(Test-Path -LiteralPath $path)){throw 'Snapshot output missing.'}
        return $path
    }
    switch($Stage){
        PrepareReplay {
            if(Test-Path (Join-Path $output 'pre-replay-snapshot.txt')){throw 'Replay preparation already has retained evidence; inspect/resume it instead of replacing its baseline.'}
            Checked python @('scripts/phase10-distributed-data.py','invariants')
            $source=Snapshot
            [IO.File]::WriteAllText((Join-Path $output 'pre-replay-snapshot.txt'),$source)
            Checked python @('scripts/phase10-distributed-data.py','prepare-replay')
            # Compile only this independent verification tool with the already audited
            # RabbitMQ.Client assembly. Application projects/images are not rebuilt.
            $env:DOTNET_CLI_HOME=Join-Path $root '.local'
            $env:NUGET_PACKAGES=Join-Path $root '.local/packages'
            Checked dotnet @('publish','infra/verification/CommerceFlow.ReplayProbe/CommerceFlow.ReplayProbe.csproj','-c','Release','-o','.local/phase10-replay-probe','-m:1','/p:UseSharedCompilation=false','/nodeReuse:false')
        }
        Replay {
            $target=$lab.Project
            $prefix=''
            if($Restored){
                $restoredLab=Get-Content .local/phase10-distributed-restore-current.json -Raw|ConvertFrom-Json
                if($restoredLab.Project -cnotmatch '^commerceflow-restore-[a-f0-9]{32}$' -or $restoredLab.SourceProject -cne $lab.Project -or $restoredLab.StateDirectory -cne $lab.StateDirectory){throw 'Restore target ownership/material mismatch.'}
                $target=$restoredLab.Project;$prefix='restored-'
            }
            if(Test-Path (Join-Path $output ($prefix+'replay-summary.json'))){throw 'This replay checkpoint is already recorded; do not repeat accepted work.'}
            $probe=Get-Content .local/phase10-replay-current.json -Raw|ConvertFrom-Json
            if($probe.Project -cne $lab.Project){throw 'Private replay inputs belong to another project.'}
            Deploy Up $target
            $runtime=(Get-Content infra/compose/images.json -Raw|ConvertFrom-Json).Images.aspnetRuntime
            $published=Join-Path $root '.local/phase10-replay-probe'
            $json=& docker run --rm --name ($target+'-replay-'+$probe.RunId) --label ('com.commerceflow.fixture='+$probe.RunId) --network ($target+'_private') --read-only --user 1654:1654 --cap-drop ALL --security-opt no-new-privileges:true --cpus 0.5 --memory 128m --tmpfs /tmp:uid=1654,gid=1654,mode=0700 --tmpfs /home/app/.dotnet:uid=1654,gid=1654,mode=0700 --mount ('type=bind,source='+$published+',target=/app,readonly') --mount ('type=bind,source='+$probe.PrivateInputs+',target=/probe,readonly') $runtime dotnet /app/CommerceFlow.ReplayProbe.dll
            if($LASTEXITCODE -ne 0){throw 'Confirmed original-message publication failed.'}
            $publication=($json -join "`n")|ConvertFrom-Json
            if($publication.Confirmed -ne $true -or $publication.PublishedOriginalMessages -lt 1){throw 'Original-message publication evidence incomplete.'}
            $deadline=[DateTime]::UtcNow.AddSeconds(90)
            do {
                $queueJson=& docker exec ($target+'-rabbitmq-1') rabbitmqctl -q list_queues -p cf_demo --formatter json name messages messages_ready messages_unacknowledged consumers
                if($LASTEXITCODE -ne 0){throw 'Owned broker drain check failed.'}
                $queues=($queueJson -join "`n")|ConvertFrom-Json
                $main=@($queues|Where-Object {$_.name -in @('cf.ordering','cf.inventory','cf.payments')})
                $drained=@($queues|Where-Object {$_.messages -ne 0 -or $_.messages_ready -ne 0 -or $_.messages_unacknowledged -ne 0}).Count -eq 0
                if($drained -and $main.Count -eq 3 -and @($main|Where-Object {$_.consumers -lt 1}).Count -eq 0){break}
                if([DateTime]::UtcNow -gt $deadline){throw 'Original-message replay did not drain through live consumers.'}
                Start-Sleep -Milliseconds 500
            }while($true)
            $dataArguments=@('scripts/phase10-distributed-data.py','invariants')
            if($Restored){$dataArguments+='--restored'}
            Checked python $dataArguments
            $after=Snapshot $target
            $before=[IO.File]::ReadAllText((Join-Path $output 'pre-replay-snapshot.txt'))
            Checked python @('scripts/compare-phase10-snapshots.py',$before,$after,'--output',(Join-Path $output ($prefix+'original-message-replay-comparison.json')))
            if($Restored){Deploy Stop $target}
            @{Passed=$true;Project=$target;PostRestoreReplayVerified=[bool]$Restored;SecurityGate='BLOCKED';PublishedOriginalMessages=$publication.PublishedOriginalMessages;Confirmed=$true;LiveConsumersDrained=$true;AllSqlRowHmacsUnchanged=$true;FinancialAndStockInvariantsPassed=$true;PostReplaySnapshot=$after}|ConvertTo-Json|Set-Content (Join-Path $output ($prefix+'replay-summary.json')) -Encoding UTF8
        }
        ColdRestore {
            if(Test-Path (Join-Path $output 'cold-restore-summary.json')){throw 'Cold restore is already recorded; preserve the existing recovered volumes and evidence.'}
            if(-not(Test-Path (Join-Path $output 'replay-summary.json'))){throw 'Complete original-message replay before cold restore.'}
            $replay=Get-Content (Join-Path $output 'replay-summary.json') -Raw|ConvertFrom-Json
            if($replay.Passed -ne $true){throw 'Replay did not pass.'}
            Deploy Backup
            Deploy Stop
            $backup='.local/phase10-backups/distributed-'+[Guid]::NewGuid().ToString('N')
            & ./scripts/phase10-recovery.ps1 -Action Archive -Project $lab.Project -BackupDirectory $backup
            if(-not $?){throw 'Owned cold archive failed.'}
            & ./scripts/phase10-recovery.ps1 -Action CheckManifest -Project $lab.Project -BackupDirectory $backup
            if(-not $?){throw 'Owned archive checksum check failed.'}
            $restore='commerceflow-restore-'+[Guid]::NewGuid().ToString('N')
            @{Project=$restore;StateDirectory=$lab.StateDirectory;Profile='Distributed';SourceProject=$lab.Project;BackupDirectory=$backup;SecurityGate='BLOCKED'}|ConvertTo-Json|Set-Content .local/phase10-distributed-restore-current.json -Encoding UTF8
            & ./scripts/phase10-recovery.ps1 -Action RestoreVolumes -Project $restore -BackupDirectory $backup
            if(-not $?){throw 'New-volume restore failed.'}
            # Start SQL only, then verify all four schemas/permissions before admission.
            $env:CF_STATE=Join-Path $root $lab.StateDirectory;$env:CF_PROFILE='Distributed'
            $env:CF_SQL_IMAGE=[IO.File]::ReadAllText((Join-Path $env:CF_STATE 'sql-image.txt')).Trim()
            $env:CF_EXPECTED_DEPLOYMENT_ID=[IO.File]::ReadAllText((Join-Path $env:CF_STATE 'deployment-id')).Trim()
            . ./scripts/phase10-portability.ps1
            $network=Get-P10DeploymentNetwork $restore Distributed
            $env:CF_PRIVATE_SUBNET=$network.Subnet;$env:CF_GATEWAY_IP=$network.Gateway
            Checked docker @('compose','-p',$restore,'-f','infra/compose/compose.yml','--profile','distributed','up','-d','--wait','sql')
            Deploy Verify $restore
            $restored=Snapshot $restore
            Checked python @('scripts/compare-phase10-snapshots.py',$replay.PostReplaySnapshot,$restored,'--output',(Join-Path $output 'cold-restore-comparison.json'))
            Deploy Up $restore
            $resumed=Snapshot $restore
            Checked python @('scripts/compare-phase10-snapshots.py',$replay.PostReplaySnapshot,$resumed,'--output',(Join-Path $output 'cold-restore-after-resume-comparison.json'))
            Deploy Stop $restore
            $manifest=Get-Content (Join-Path $backup 'manifest.json') -Raw|ConvertFrom-Json
            @{Passed=$true;SecurityGate='BLOCKED';SourceProject=$lab.Project;RestoredProject=$restore;VolumesRestored=@($manifest.Volumes).Count;OwnedDatabases=4;ExactBeforeAndAfterResumeHmacsMatched=$true;SourceAndRestoredStopped=$true;ExistingVolumesDeleted=$false}|ConvertTo-Json|Set-Content (Join-Path $output 'cold-restore-summary.json') -Encoding UTF8
        }
    }
}finally{foreach($name in $environmentNames){[Environment]::SetEnvironmentVariable($name,$savedEnvironment[$name])};Pop-Location}
