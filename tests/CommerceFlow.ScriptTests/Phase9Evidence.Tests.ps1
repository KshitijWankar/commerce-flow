$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/phase9-test-evidence.ps1')
$run=Join-Path $root ('artifacts/phase9/focused/evidence-parser-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $run|Out-Null
$cases=New-Object 'System.Collections.Generic.List[string]'
function Report([string]$Case,[string]$File,[string[]]$Outcomes,[string[]]$Names=@()) {
    $directory=Join-Path $run $Case;New-Item -ItemType Directory -Force $directory|Out-Null
    $results='';$passed=@($Outcomes|Where-Object {$_ -ceq 'Passed'}).Count;$failed=@($Outcomes|Where-Object {$_ -ceq 'Failed'}).Count
    for($i=0;$i -lt $Outcomes.Count;$i++){
        $name=if($Names.Count){$Names[$i]}else{'Fixture.'+$File+'.'+$i}
        $results+='<UnitTestResult testName="'+[Security.SecurityElement]::Escape($name)+'" outcome="'+$Outcomes[$i]+'" />'
    }
    $xml='<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'+$results+'</Results><ResultSummary><Counters total="'+$Outcomes.Count+'" passed="'+$passed+'" failed="'+$failed+'" /></ResultSummary></TestRun>'
    [IO.File]::WriteAllText((Join-Path $directory ($File+'.trx')),$xml,(New-Object Text.UTF8Encoding($false)))
    return $directory
}
function Rejected([string]$Case,[scriptblock]$Action,[string]$Message) {
    $errorRecord=$null;try{& $Action}catch{$errorRecord=$_}
    if(-not $errorRecord -or $errorRecord.Exception.Message -notmatch $Message){throw ('Expected specific evidence rejection: '+$Case)}
    $cases.Add($Case)
}
# Match the real 16 integration + empty unit + 31 broker layout, including missing Results.
$d=Report 'actual-layout' 'integration' (@('Passed')*16)
[void](Report 'actual-layout' 'broker' (@('Passed')*31))
[IO.File]::WriteAllText((Join-Path $d 'empty-unit.trx'),'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><ResultSummary><Counters total="0" passed="0" failed="0" /></ResultSummary></TestRun>')
$read=@(Read-P9Cases $d);Assert-P9FocusedCases $read
if($read.Count -ne 47 -or @($read|Where-Object {$null -eq $_}).Count){throw 'Zero-result report inserted a phantom case.'}
$cases.Add('16-plus-0-plus-31-is-exactly-47')
$d=Report 'empty-only' 'empty' @();if(@(Read-P9Cases $d).Count -ne 0){throw 'Empty report was not zero cases.'};$cases.Add('empty-report-is-zero')
$d=Report 'singleton' 'one' @('Passed') @('Theory(value: "A ? B")')
$one=@(Read-P9Cases $d);if($one.Count -ne 1 -or $one[0].testName -cne 'Theory(value: "A ? B")'){throw 'Singleton identity was enumerated or normalized.'};$cases.Add('singleton-and-unicode-identity-preserved')
$d=Report 'nested' 'valid' (@('Passed')*47)
[void](Report 'nested/provider-preflight' 'separate' @('Passed'));Assert-P9FocusedCases @(Read-P9Cases $d);$cases.Add('preflight-subdirectory-is-not-suite-evidence')
foreach($outcome in @('Failed','NotExecuted')){
    $d=Report $outcome 'suite' (@('Passed')*46+@($outcome))
    Rejected $outcome {Assert-P9FocusedCases @(Read-P9Cases $d)} 'All 47 focused repair cases'
}
foreach($count in @(46,48)){
    $d=Report ('count-'+$count) 'suite' (@('Passed')*$count)
    Rejected ('count-'+$count) {Assert-P9FocusedCases @(Read-P9Cases $d)} 'All 47 focused repair cases'
}
$d=Report 'duplicates' 'suite' (@('Passed')*47) (@('same-identity')*47)
Rejected 'duplicate-identities' {Assert-P9FocusedCases @(Read-P9Cases $d)} 'UniqueIdentities=1'
foreach($invalid in @('total','passed','namespace')){
    $d=Report ('invalid-'+$invalid) 'suite' @('Passed');$path=Join-Path $d 'suite.trx';$xml=[IO.File]::ReadAllText($path)
    if($invalid -eq 'total'){$xml=$xml.Replace('total="1"','total="2"')}
    if($invalid -eq 'passed'){$xml=$xml.Replace('passed="1"','passed="0"')}
    if($invalid -eq 'namespace'){$xml=$xml.Replace('http://microsoft.com/schemas/VisualStudio/TeamTest/2010','urn:unexpected')}
    [IO.File]::WriteAllText($path,$xml)
    Rejected ('invalid-'+$invalid) {Read-P9Cases $d|Out-Null} 'TRX .*mismatch|missing counters'
}
@{Passed=$true;Count=$cases.Count;Cases=$cases;Evidence='Evidence parsing contracts only; no real SQL/broker/browser success claim'}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
Write-Output ('TRX evidence parsing checks passed: '+$cases.Count+'/'+$cases.Count+'. Evidence: '+$run)
