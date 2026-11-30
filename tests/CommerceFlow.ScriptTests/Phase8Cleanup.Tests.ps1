$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/phase8-cleanup.ps1')
$project='cfphase8-'+('a'*32);$runId='a'*32
$report=Join-Path $root ('artifacts/phase8/focused/cleanup-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $report|Out-Null
$script:commands=@();$script:scenario='';$script:stateReads=0
# State-machine unit checks only: this replaces Docker command execution, not
# any SQL/RabbitMQ business test or integration acceptance gate.
function Invoke-P8DockerCleanupCommand([string[]]$Arguments){
    $script:commands+=,($Arguments -join ' ')
    if($Arguments[0] -eq 'inspect'){
        if($script:scenario -eq 'absent'){return @{ExitCode=1;Output='Error: No such object: generated fixture'}}
        if($Arguments[2] -like '*Labels*'){
            $owner=if($script:scenario -eq 'wrong-owner'){'operator-project'}else{$project}
            return @{ExitCode=0;Output=(@{'com.docker.compose.project'=$owner}|ConvertTo-Json)}
        }
        $script:stateReads++
        $paused=$script:scenario -in @('paused','unpause-race')
        if($script:scenario -eq 'unpause-race' -and $script:stateReads -gt 1){$paused=$false}
        $running=$script:scenario -ne 'stopped'
        return @{ExitCode=0;Output=(@{Running=$running;Paused=$paused;Status=$(if($running){'running'}else{'exited'})}|ConvertTo-Json)}
    }
    if($Arguments[0] -in @('ps','volume')){return @{ExitCode=0;Output=$(if($script:scenario -eq 'leftover-resource'){'unexpected-owned-resource'}else{''})}}
    if($Arguments[0] -eq 'unpause'){return @{ExitCode=$(if($script:scenario -eq 'unpause-race'){1}else{0});Output='fixture unpause'}}
    if($Arguments -contains 'down'){return @{ExitCode=$(if($script:scenario -eq 'down-failure'){1}else{0});Output='fixture down'}}
    return @{ExitCode=0;Output='fixture logs'}
}
$cases=@()
foreach($scenario in @('running','stopped','paused','absent','unpause-race','wrong-owner','down-failure','unsafe-project','primary-failure','leftover-resource')){
    $script:scenario=$scenario;$script:commands=@();$script:stateReads=0
    $selected=if($scenario -eq 'unsafe-project'){'operator-project'}else{$project}
    $result=Remove-P8OwnedBroker -Root $root -Project $selected -RunId $runId -ReportDirectory $report
    $expected=$scenario -notin @('wrong-owner','down-failure','unsafe-project','leftover-resource')
    if($result.Passed -ne $expected){throw "Unexpected cleanup outcome: $scenario"}
    $unpauses=@($script:commands|Where-Object {$_ -like 'unpause *'}).Count
    if($scenario -in @('paused','unpause-race')){if($unpauses -ne 1){throw 'Paused fixture was not unpaused exactly once.'}}
    elseif($unpauses -ne 0){throw "Unpause issued for an unpaused/stopped/absent fixture: $scenario"}
    if($scenario -in @('wrong-owner','unsafe-project') -and @($script:commands|Where-Object {$_ -match ' down '}).Count -ne 0){throw 'Foreign project cleanup was attempted.'}
    if($scenario -eq 'primary-failure'){
        $script:scenario='down-failure'
        try{try{throw 'original test failure'}finally{$ignored=Remove-P8OwnedBroker -Root $root -Project $project -RunId $runId -ReportDirectory $report}}
        catch{if($_.Exception.Message -cne 'original test failure'){throw 'Cleanup masked the original exception.'}}
    }
    $cases+=,$scenario
}
# Recorded failure recovery must ignore an active run with no failure record,
# and must not touch the current run even if a failure record already exists.
$fixtureRoot=Join-Path $report 'recorded-fixtures';$phase=Join-Path $fixtureRoot 'artifacts/phase8'
foreach($id in @($runId,('b'*32),('c'*32))){
    $directory=Join-Path $phase ('acceptance-'+$id);New-Item -ItemType Directory -Force $directory|Out-Null
    @{Project=('cfphase8-'+$id)}|ConvertTo-Json|Set-Content (Join-Path $directory 'broker-fixture.json') -Encoding UTF8
    if($id -ne ('c'*32)){@{RunId=$id;Phase8Complete=$false}|ConvertTo-Json|Set-Content (Join-Path $directory 'failed-attempt.json') -Encoding UTF8}
}
$script:scenario='running';$script:commands=@();$script:stateReads=0
Remove-P8FailedBrokerFixtures -Root $fixtureRoot -CurrentRunId ('b'*32)|Out-Null
$downs=@($script:commands|Where-Object {$_ -match ' down '})
if($downs.Count -ne 1 -or $downs[0] -notmatch ('-p '+[regex]::Escape($project)+' ')){throw 'Recorded recovery touched a current/in-progress/foreign project.'}
$cases+=,'recorded-failed-run-only'
$script:commands=@()
Remove-P8FailedBrokerFixtures -Root $fixtureRoot -CurrentRunId ('b'*32)|Out-Null
if($script:commands.Count -ne 0){throw 'Successfully cleaned historical fixture was replayed.'}
$cases+=,'recorded-cleanup-idempotent'
@{Passed=$true;Cases=$cases;Kind='PowerShell cleanup state checks; no real broker acceptance claimed'}|ConvertTo-Json|Set-Content (Join-Path $report 'verification.json') -Encoding UTF8
Write-Output "Cleanup state checks passed: $($cases.Count)/$($cases.Count). Evidence: $report"
