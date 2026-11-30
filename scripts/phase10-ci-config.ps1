#requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$id=[Guid]::NewGuid().ToString('N')
$output=Join-Path $root ('artifacts/phase10/ci-config-'+$id)
New-Item -ItemType Directory -Force $output|Out-Null
$names=@('CF_STATE','CF_PROFILE','CF_SQL_IMAGE','CF_EXPECTED_DEPLOYMENT_ID','CF_RELEASE','CF_TEST_RUN_ID')
$saved=@{};foreach($name in $names){$saved[$name]=[Environment]::GetEnvironmentVariable($name)}
$passed=$false;$configurations=0
Push-Location $root
try {
    $pin=(Get-Content infra/verification/tool-versions.json -Raw|ConvertFrom-Json).Actionlint
    $windows=$env:OS -eq 'Windows_NT'
    $archive=if($windows){'actionlint_'+$pin.Version+'_windows_amd64.zip'}else{'actionlint_'+$pin.Version+'_linux_amd64.tar.gz'}
    $expected=if($windows){$pin.WindowsSha256}else{$pin.LinuxSha256}
    $folder=Join-Path $root ('.local/phase10-ci-tools/actionlint-'+$pin.Version)
    New-Item -ItemType Directory -Force $folder|Out-Null
    $download=Join-Path $folder $archive
    if(-not(Test-Path $download)){
        Invoke-WebRequest -UseBasicParsing -Uri ('https://github.com/rhysd/actionlint/releases/download/v'+$pin.Version+'/'+$archive) -OutFile $download
    }
    if((Get-FileHash $download -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expected){throw 'Actionlint archive provenance/hash mismatch.'}
    # Extract only after verifying the pinned official release artifact.
    if($windows){Expand-Archive -LiteralPath $download -DestinationPath $folder -Force;$binary=Join-Path $folder 'actionlint.exe'}
    else{& tar -xzf $download -C $folder;if($LASTEXITCODE -ne 0){throw 'Actionlint extraction failed.'};$binary=Join-Path $folder 'actionlint'}
    & $binary -version | Set-Content (Join-Path $output 'actionlint-version.txt')
    if($LASTEXITCODE -ne 0){throw 'Actionlint version check failed.'}
    & $binary -color .github/workflows/phase10.yml
    if($LASTEXITCODE -ne 0){throw 'Workflow semantic validation failed.'}
    # Config parsing only: these placeholders are never used to start a service.
    $env:CF_STATE=Join-Path $root '.local/phase10-config-placeholder'
    $env:CF_PROFILE='Atomic';$env:CF_RELEASE='phase10-local'
    $env:CF_EXPECTED_DEPLOYMENT_ID='00000000000000000000000000000000'
    $env:CF_TEST_RUN_ID=$id
    $env:CF_SQL_IMAGE=(Get-Content infra/compose/images.json -Raw|ConvertFrom-Json).Images.sqlObserved
    foreach($overlay in @('','infra/compose/development.yml','infra/compose/testing.yml','infra/compose/acceptance.yml')){
        $options=@('compose','-p',('commerceflow-acceptance-'+$id),'-f','infra/compose/compose.yml')
        if($overlay){$options+=@('-f',$overlay)}
        if($overlay -eq 'infra/compose/acceptance.yml'){$env:CF_PROFILE='Distributed';$options+=@('--profile','distributed')}
        & docker @options config --quiet
        if($LASTEXITCODE -ne 0){throw ('Deployment configuration validation failed: '+$overlay)}
        $configurations++
    }
    $passed=$true
} finally {
    foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$saved[$name])}
    @{Passed=$passed;Scope='WorkflowAndComposeStaticValidation';ActionlintVersion=$pin.Version;ArchiveSha256=$expected;WorkflowSha256=(Get-FileHash .github/workflows/phase10.yml -Algorithm SHA256).Hash;ComposeConfigurationsValidated=$configurations;HostedExecutionVerified=$false;ImageSecurityGate='BLOCKED';ContainersStarted=$false}|ConvertTo-Json|Set-Content (Join-Path $output 'summary.json') -Encoding UTF8
    Pop-Location
}
