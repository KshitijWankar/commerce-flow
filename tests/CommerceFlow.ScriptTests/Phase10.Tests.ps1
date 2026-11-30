$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/phase10-portability.ps1')
. (Join-Path $root 'scripts/phase10-test-evidence.ps1')
$count=0
function Denied([scriptblock]$Operation){
    $rejected=$false;try{& $Operation}catch{$rejected=$true}
    if(-not $rejected){throw 'An unsafe deployment operation was accepted.'}
    $script:count++
}
Push-Location $root
try{
    Denied {& ./scripts/deploy-phase10.ps1 -Action Up -Project unrelated-project}
    Denied {& ./scripts/deploy-phase10.ps1 -Action Up -StateDirectory ../foreign-state}
    Denied {& ./scripts/deploy-phase10.ps1 -Action Down}
    Denied {& ./scripts/deploy-phase10.ps1 -Action Up -Project commerceflow-demo -AcceptanceFixture}
    Denied {& ./scripts/phase10-recovery.ps1 -Action RestoreVolumes -Project unrelated-project -BackupDirectory ../foreign-backup}
    Denied {New-P10TestConnection CommerceFlow}
    Denied {New-P10TestConnection CommerceFlowBrowserTests_operator}
    $baseline=@(1..411|ForEach-Object {'accepted-'+$_})
    $cases=@(1..422|ForEach-Object {@{testName=if($_ -le 411){'accepted-'+$_}else{'added-'+$_};outcome='Passed'}})
    Assert-P10AcceptedCases $cases $baseline;$count++
    Denied {Assert-P10AcceptedCases @($cases[0..420]) $baseline}
    $duplicate=@($cases)+@();$duplicate[421]=$cases[0]
    Denied {Assert-P10AcceptedCases $duplicate $baseline}
    $missing=@($cases)+@();$missing[0]=@{testName='replacement';outcome='Passed'}
    Denied {Assert-P10AcceptedCases $missing $baseline}
    $skipped=@($cases)+@();$skipped[421]=@{testName='added-422';outcome='NotExecuted'}
    Denied {Assert-P10AcceptedCases $skipped $baseline}
    $listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,0)
    try{$listener.Start();$port=$listener.LocalEndpoint.Port;if(-not(Test-P10ListeningPort $port)){throw 'An occupied TCP port was missed.'};$count++}finally{$listener.Stop()}
    $parserErrors=@()
    foreach($file in Get-ChildItem scripts -Filter '*phase10*.ps1'){
        $tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile($file.FullName,[ref]$tokens,[ref]$errors)
        $parserErrors+=@($errors)
        if($file.Name -in @('deploy-phase10.ps1','verify-phase10.ps1','phase10-recovery.ps1') -and -not $ast.ParamBlock){throw 'Deployment entry point has no genuine parameter block.'}
    }
    if($parserErrors.Count){throw 'Phase 10 PowerShell parsing failed.'};$count++
    foreach($path in @('browser-storefront-fixture.ps1','browser-distributed-fixture.ps1','browser-operations-fixture.ps1')){
        $tokens=$null;$errors=$null;$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $root ('scripts/'+$path)),[ref]$tokens,[ref]$errors)
        if($errors.Count -or $ast.EndBlock.Statements.Count -ne 1 -or $ast.EndBlock.Statements[0] -isnot [Management.Automation.Language.FunctionDefinitionAst]){throw 'Importing a browser fixture must only define its function.'}
    };$count++
    foreach($path in @('verify-phase10.ps1','verify-phase10-linux.ps1','phase10-windows-acceptance.ps1','phase10-browser-acceptance.ps1')){
        $content=[IO.File]::ReadAllText((Join-Path $root ('scripts/'+$path)))
        if($content -match '(?i)(?:&|\.)\s+[^\r\n]*scripts[/\\]verify-(?:phase[1-9][.-]|browser\.|distributed-browser\.)'){throw 'Phase 10 must not invoke a historical verification entry point.'}
    };$count++
    foreach($path in @('infra/compose/prepare.sh','infra/compose/sql/start.sh')){
        if([IO.File]::ReadAllText((Join-Path $root $path)).Contains("`r")){throw 'Linux container entry points must use LF line endings.'}
    };$count++
    Write-Output ($count.ToString()+' Phase 10 deployment safety checks passed; no Docker/database mutations performed.')
}finally{Pop-Location}
