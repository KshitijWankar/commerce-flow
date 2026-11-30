$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/phase9-node-process.ps1')
$run=Join-Path $root ('artifacts/phase9/focused/node-process-'+[Guid]::NewGuid().ToString('N'));New-Item -ItemType Directory -Force $run|Out-Null
$cases=@()
foreach($case in @('passing-runner','failing-runner','passing-tap-nonzero-exit','post-test-async-failure')){
    $directory=Join-Path $run $case;New-Item -ItemType Directory -Force $directory|Out-Null
    $script=Join-Path $directory 'fixture.mjs'
    $content=switch($case){
        'passing-runner'{"import {test} from 'node:test'; test('real passing process',()=>{});"}
        'failing-runner'{"import {test} from 'node:test'; import assert from 'node:assert/strict'; test('real failing process',()=>assert.fail('expected fixture failure'));"}
        'passing-tap-nonzero-exit'{"console.log('TAP version 13\n1..1\nok 1 - reported pass\n# pass 1\n# fail 0'); process.exitCode=7;"}
        'post-test-async-failure'{"console.log('TAP version 13\n1..1\nok 1 - reported pass\n# pass 1\n# fail 0'); setImmediate(()=>{throw new Error('expected asynchronous fixture failure')});"}
    }
    [IO.File]::WriteAllText($script,$content)
    $arguments=if($case -in @('passing-runner','failing-runner')){@('--test','--test-reporter=tap',('"'+$script+'"'))}else{@(('"'+$script+'"'))}
    $process=$null
    try{
        $process=Start-P9NodeTestProcess -Root $root -ReportDirectory $directory -Arguments $arguments
        $deadline=[DateTimeOffset]::UtcNow.AddSeconds(10)
        while(-not $process.HasExited){if([DateTimeOffset]::UtcNow -ge $deadline){throw 'Fixture Node did not exit within its bounded deadline.'};Start-Sleep -Milliseconds 10}
        $failure=$null;try{$result=Complete-P9NodeTestProcess -Process $process -ReportDirectory $directory}catch{$failure=$_}
        $evidence=Get-Content (Join-Path $directory 'node-process.json') -Raw|ConvertFrom-Json
        if(-not $evidence.ExitCodeKnown -or -not $evidence.HasExited){throw 'Process completion evidence is unavailable.'}
        if($case -eq 'passing-runner'){
            if($failure -or $evidence.ExitCode -ne 0){throw 'Real passing Node process rejected.'}
            $tap=Get-Content (Join-Path $directory 'feature-browser.tap') -Raw
            if($tap -notmatch '(?m)^# pass 1\s*$' -or $tap -notmatch '(?m)^# fail 0\s*$'){throw 'Passing runner output was not drained completely.'}
        }else{
            if(-not $failure -or $evidence.ExitCode -eq 0 -or $failure.Exception.Message -notmatch 'Node process failed with exit code'){throw ('Nonzero process incorrectly accepted: '+$case)}
            if($case -eq 'passing-tap-nonzero-exit' -and $evidence.ExitCode -ne 7){throw 'Exact nonzero exit code lost.'}
            if($case -eq 'post-test-async-failure' -and $evidence.StandardError.Bytes -eq 0){throw 'Asynchronous failure stderr was not drained.'}
        }
        $cases+=@{Name=$case;Passed=$true;ObservedExitCode=$evidence.ExitCode}
    }finally{
        if($process){if(-not $process.HasExited){$process.Kill();$process.WaitForExit(5000)|Out-Null};$process.Dispose()}
    }
}
foreach($value in @($null,'0')){
    $failure=$null;try{Assert-P9NodeExitCode -ExitCode $value}catch{$failure=$_}
    if(-not $failure -or $failure.Exception.Message -notmatch 'unavailable'){throw 'Unknown/untyped exit evidence was accepted as zero.'}
    $cases+=@{Name=$(if($null -eq $value){'null-exit-rejected'}else{'untyped-exit-rejected'});Passed=$true}
}
@{Passed=$true;Count=$cases.Count;Cases=$cases;Evidence='Real Node process/exit/redirection contracts, not CommerceFlow service acceptance'}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
Write-Output ('Node process lifecycle checks passed: '+$cases.Count+'/'+$cases.Count+'. Evidence: '+$run)
