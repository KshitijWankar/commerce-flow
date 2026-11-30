$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/phase8-cleanup.ps1')
. (Join-Path $root 'scripts/phase9-fixtures.ps1')
$id='b'*32;$project='cfphase9-'+$id;$container=$project+'-redis-1'
$report=Join-Path $root ('artifacts/phase9/focused/redis-cleanup-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $report|Out-Null
$script:scenario='';$script:commands=@();$script:down=$false
# Orchestration unit checks only. Actual Redis/SQL/process tests stay mandatory.
function Invoke-P8DockerCleanupCommand([string[]]$Arguments){
    $script:commands+=,($Arguments -join ' ')
    if($Arguments[0] -eq 'inspect'){
        if($script:scenario -eq 'absent'){return @{ExitCode=1;Output='Error: No such object: fixture'}}
        if($script:scenario -eq 'engine-denied'){return @{ExitCode=1;Output='Docker access denied'}}
        if($Arguments[2] -eq '{{json .State}}'){
            $paused=$script:scenario -eq 'paused' -or ($script:scenario -eq 'unpause-race' -and @($script:commands|Where-Object {$_ -like 'unpause *'}).Count -eq 0)
            return @{ExitCode=0;Output=(@{Running=($script:scenario -ne 'stopped');Paused=$paused}|ConvertTo-Json -Compress)}
        }
        if($Arguments[2] -ne '{{json .Config.Labels}}'){throw 'Unsafe native template or unexpected inspection.'}
        $owner=if($script:scenario -eq 'wrong-owner'){'operator'}else{$project}
        $service=if($script:scenario -eq 'wrong-service'){'unrelated'}else{'redis'}
        return @{ExitCode=0;Output=(@{'com.docker.compose.project'=$owner;'com.docker.compose.service'=$service}|ConvertTo-Json -Compress)}
    }
    if($Arguments[0] -eq 'ps'){
        $names=if($script:down -or $script:scenario -eq 'absent'){''}elseif($script:scenario -eq 'foreign-member'){$container+"`noperator-container"}else{$container}
        return @{ExitCode=0;Output=$names}
    }
    if($Arguments[0] -eq 'volume'){return @{ExitCode=0;Output=''}}
    if($Arguments -contains 'down'){$script:down=$true;return @{ExitCode=$(if($script:scenario -eq 'down-failure'){1}else{0});Output='fixture down'}}
    if($Arguments[0] -eq 'unpause' -and $script:scenario -eq 'unpause-race'){return @{ExitCode=1;Output='already unpaused'}}
    return @{ExitCode=0;Output='fixture operation'}
}
$cases=@()
foreach($case in @('running','stopped','paused','absent','unpause-race','wrong-owner','wrong-service','foreign-member','engine-denied','unsafe-project','down-failure')){
    $script:scenario=$case;$script:commands=@();$script:down=$false
    $selected=if($case -eq 'unsafe-project'){'operator-project'}else{$project}
    $result=Remove-P9OwnedRedis -Root $root -Project $selected -RunId $id -ReportDirectory $report
    $expected=$case -in @('running','stopped','paused','absent','unpause-race')
    if($result.Passed -ne $expected){throw "Redis cleanup outcome incorrect: $case"}
    $unpauses=@($script:commands|Where-Object {$_ -like 'unpause *'}).Count
    if($case -in @('paused','unpause-race')){if($unpauses -ne 1){throw 'Paused Redis was not unpaused once.'}}elseif($unpauses -ne 0){throw 'Unpause issued for non-paused Redis.'}
    if($case -in @('wrong-owner','wrong-service','foreign-member','engine-denied','unsafe-project') -and @($script:commands|Where-Object {$_ -match ' down '}).Count){throw 'Unverified resources were selected for mutation.'}
    $cases+=@{Name=$case;Passed=$true}
}
@{Passed=$true;Cases=$cases}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $report 'verification.json') -Encoding UTF8
Write-Output '11/11 isolated Redis cleanup safety checks passed. These are not real Redis acceptance.'
