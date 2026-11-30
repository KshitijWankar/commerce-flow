#requires -Version 5.1
[CmdletBinding()]
param([ValidateSet('Focused','WindowsFocused','WindowsDotNet','WindowsRegression','LinuxAcceptance')][string]$Layer='Focused')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
Push-Location $root
$run=Join-Path $root ('artifacts/phase10/'+$Layer.ToLowerInvariant()+'-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $run|Out-Null
$passed=$false
$resourceNames=@('MSBUILDDISABLENODEREUSE','DOTNET_CLI_USE_MSBUILD_SERVER','UseSharedCompilation')
$resourceSaved=@{};foreach($name in $resourceNames){$resourceSaved[$name]=[Environment]::GetEnvironmentVariable($name)}
# Keep idle compiler/build nodes out of the budget while real SQL/browser suites run.
$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_USE_MSBUILD_SERVER='0';$env:UseSharedCompilation='false'
function Checked([string]$Exe,[string[]]$Arguments){& $Exe @Arguments;if($LASTEXITCODE -ne 0){throw ($Exe+' failed with exit '+$LASTEXITCODE)}}
try {
    if($Layer -eq 'LinuxAcceptance'){
        & ./scripts/verify-phase10-linux.ps1
        if(-not $?){throw 'Linux acceptance failed.'}
    }elseif($Layer -eq 'WindowsFocused'){
        & ./scripts/phase10-windows-failures.ps1
        if(-not $?){throw 'Previously failed Windows cases did not pass.'}
    }elseif($Layer -in @('WindowsDotNet','WindowsRegression')){
        if($env:OS -ne 'Windows_NT'){throw 'Windows compatibility requires Windows/LocalDB.'}
        $memory=Get-CimInstance Win32_OperatingSystem
        $available=[long]$memory.FreePhysicalMemory*1024
        @{AvailableBytes=$available;RequiredAvailableBytes=2GB;RecordedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $run 'host-memory.json') -Encoding UTF8
        $minimum=if($Layer -eq 'WindowsDotNet'){1GB}else{2GB}
        if($available -lt $minimum){throw 'Insufficient available host RAM for the selected Windows stage; free unused host resources before retrying.'}
        $stage=if($Layer -eq 'WindowsDotNet'){'DotNet'}else{'All'}
        & ./scripts/phase10-windows-acceptance.ps1 -Stage $stage
        if(-not $?){throw 'Phase 10 Windows acceptance failed.'}
    }else{
        Checked dotnet @('restore','CommerceFlow.sln')
        Checked dotnet @('build','CommerceFlow.sln','--no-restore','-m:1')
        Checked dotnet @('test','tests/CommerceFlow.UnitTests','--no-build','--no-restore','--logger','trx;LogFileName=unit.trx','--results-directory',$run)
        Checked dotnet @('test','tests/CommerceFlow.IntegrationTests','--no-build','--no-restore','--filter','FullyQualifiedName~Phase10DeploymentTests','--logger','trx;LogFileName=deployment.trx','--results-directory',$run)
        & ./tests/CommerceFlow.ScriptTests/LocalDevelopment.Tests.ps1
        if(-not $?){throw 'Windows launcher contracts failed.'}
        & ./tests/CommerceFlow.ScriptTests/Phase10.Tests.ps1
        if(-not $?){throw 'Phase 10 deployment/evidence safety checks failed.'}
        Checked node @('scripts/verify-web-assets.mjs')
    }
    $passed=$true
} finally {
    # No subset can certify the cross-platform acceptance, restore, rollout or CI gates.
    @{Layer=$Layer;LayerPassed=$passed;Phase10Complete=$false;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $run 'summary.json') -Encoding UTF8
    foreach($name in $resourceNames){[Environment]::SetEnvironmentVariable($name,$resourceSaved[$name])}
    Pop-Location
}
