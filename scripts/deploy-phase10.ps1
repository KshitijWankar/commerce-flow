#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateSet('Initialize','ResolveSqlImage','Build','Prepare','Migrate','Seed','ProvisionAdministrator','Up','Stop','Verify','Backup','Snapshot','Stats')][string]$Action,
    [ValidateSet('Atomic','Distributed')][string]$Profile='Atomic',
    [string]$StateDirectory='.local/phase10-demo',
    [string]$Project='commerceflow-demo',
    [string]$SqlImage,
    [switch]$Diagnostics,
    [switch]$AcceptanceFixture
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
if($Profile -eq 'Distributed'){
    if(-not $PSBoundParameters.ContainsKey('Project')){$Project='commerceflow-demo-distributed'}
    if(-not $PSBoundParameters.ContainsKey('StateDirectory')){$StateDirectory='.local/phase10-demo-distributed'}
}
$root=Split-Path $PSScriptRoot -Parent
Push-Location $root
$names=@('CF_STATE','CF_PROFILE','CF_SQL_IMAGE','CF_CACHE_MODE','CF_BACKUP_ID','CF_PRIVATE_SUBNET','CF_GATEWAY_IP','CF_EXPECTED_DEPLOYMENT_ID','CommerceFlowAdmin__Email','CommerceFlowAdmin__Password')
$saved=@{};foreach($name in $names){$saved[$name]=[Environment]::GetEnvironmentVariable($name,'Process')}
function Invoke-Checked([string]$Executable,[string[]]$Arguments){
    & $Executable @Arguments
    if($LASTEXITCODE -ne 0){throw ($Executable+' failed with exit '+$LASTEXITCODE)}
}
try {
    if($Project -cnotmatch '^commerceflow-(demo(-distributed)?|acceptance-[a-f0-9]{32}|restore-[a-f0-9]{32})$'){throw 'Use an explicitly owned CommerceFlow deployment project.'}
    if($AcceptanceFixture -and $Project -cnotmatch '^commerceflow-acceptance-[a-f0-9]{32}$'){throw 'Acceptance timing is restricted to a uniquely owned acceptance project.'}
    $state=[IO.Path]::GetFullPath((Join-Path $root $StateDirectory))
    if(-not $state.StartsWith((Join-Path $root '.local')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Private deployment material must stay under this workspace .local directory.'}
    if($Action -eq 'Initialize'){
        Invoke-Checked 'dotnet' @('run','--project','tools/CommerceFlow.Deployment','--no-launch-profile','--','initialize',$state)
        if($env:OS -eq 'Windows_NT'){
            $identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
            Invoke-Checked 'icacls.exe' @($state,'/inheritance:r','/grant:r',($identity+':(OI)(CI)F'))
        }
        Write-Output 'Private credentials and CA generated once. Retain this directory; no host trust store was changed.'
        return
    }
    if(-not(Test-Path (Join-Path $state 'deployment-id'))){throw 'Initialize a new deployment first.'}
    $env:CF_STATE=$state.Replace('\','/');$env:CF_PROFILE=$Profile
    $env:CF_EXPECTED_DEPLOYMENT_ID=[IO.File]::ReadAllText((Join-Path $state 'deployment-id')).Trim()
    $env:CF_CACHE_MODE=if($Profile -eq 'Distributed'){'Redis'}else{'Disabled'}
    $imageFile=Join-Path $state 'sql-image.txt'
    if($Action -eq 'ResolveSqlImage'){
        # A mutable discovery tag is resolved once; all later actions require the digest.
        Invoke-Checked 'docker' @('pull','mcr.microsoft.com/mssql/server:2025-latest')
        $digest=& docker image inspect mcr.microsoft.com/mssql/server:2025-latest --format '{{index .RepoDigests 0}}'
        if($LASTEXITCODE -ne 0 -or $digest -cnotmatch '^mcr.microsoft.com/mssql/server@sha256:[a-f0-9]{64}$'){throw 'SQL digest resolution failed.'}
        if(Test-Path $imageFile){throw 'SQL image is already pinned; review an explicit release upgrade separately.'}
        [IO.File]::WriteAllText($imageFile,$digest)
        Write-Output 'SQL digest recorded. Scan and review this artifact before Up.';return
    }
    if(-not $SqlImage){if(-not(Test-Path $imageFile)){throw 'ResolveSqlImage or supply a reviewed -SqlImage digest.'};$SqlImage=[IO.File]::ReadAllText($imageFile).Trim()}
    if($SqlImage -cnotmatch '^mcr.microsoft.com/mssql/server@sha256:[a-f0-9]{64}$'){throw 'Use a reviewed immutable SQL Server 2025 image digest.'}
    $env:CF_SQL_IMAGE=$SqlImage
    $network=Get-P10DeploymentNetwork $Project $Profile
    $env:CF_PRIVATE_SUBNET=$network.Subnet;$env:CF_GATEWAY_IP=$network.Gateway
    $args=@('compose','--project-name',$Project,'-f','infra/compose/compose.yml')
    if($Diagnostics){$args+=@('-f','infra/compose/development.yml')}
    if($AcceptanceFixture){$args+=@('-f','infra/compose/acceptance.yml')}
    if($Profile -eq 'Distributed'){$args+=@('--profile','distributed')}
    switch($Action){
        Build {foreach($service in @('api','web','gateway','inventory','payments','notifications','operator')){Invoke-Checked 'docker' ($args+@('--profile','*','build','--pull',$service))}}
        Prepare {Invoke-Checked 'docker' ($args+@('--profile','tools','run','--rm','--no-deps','prepare'))}
        Migrate {
            Invoke-Checked 'docker' ($args+@('up','-d','--wait','sql'))
            if($Profile -eq 'Distributed'){Invoke-Checked 'docker' ($args+@('up','-d','--wait','rabbitmq','redis'))}
            Invoke-Checked 'docker' ($args+@('--profile','tools','run','--rm','operator','migrate'))
        }
        Seed {Invoke-Checked 'docker' ($args+@('run','--rm','--no-deps','api','--seed=true'))}
        ProvisionAdministrator {
            $env:CommerceFlowAdmin__Email=Read-Host 'Administrator email (existing accounts require their current password)'
            $secret=Read-Host 'Administrator password' -AsSecureString
            $handle=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
            try {
                $env:CommerceFlowAdmin__Password=[Runtime.InteropServices.Marshal]::PtrToStringBSTR($handle)
                # Values never enter native command arguments or normal service configuration.
                Invoke-Checked 'docker' ($args+@('run','--rm','--no-deps','-e','CommerceFlowAdmin__Email','-e','CommerceFlowAdmin__Password','api','--provision-admin=true'))
            } finally {[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($handle);$secret.Dispose();$env:CommerceFlowAdmin__Password=$null;$env:CommerceFlowAdmin__Email=$null}
        }
        Up {
            Invoke-Checked 'docker' ($args+@('--profile','tools','run','--rm','operator','verify'))
            $backends=@('sql','notifications','api','web')
            if($Profile -eq 'Distributed'){$backends=@('sql','rabbitmq','redis','notifications','inventory','payments','api','web')}
            # Serialize cold host initialization on the 16 GiB demonstration PC.
            foreach($backend in $backends){Invoke-Checked 'docker' ($args+@('up','-d','--no-deps','--wait','--wait-timeout','240',$backend))}
            Invoke-Checked 'docker' ($args+@('--profile','tools','run','--rm','operator','readiness'))
            Invoke-Checked 'docker' ($args+@('up','-d','--wait','--wait-timeout','90','gateway'))
            Write-Output 'Demonstration: https://localhost:7443/ (trust the generated public CA explicitly first).'
        }
        Stop {Invoke-Checked 'docker' ($args+@('stop','--timeout','45'))}
        Verify {Invoke-Checked 'docker' ($args+@('--profile','tools','run','--rm','operator','verify'))}
        Backup {
            # Quiesce admission AND workers. Broker and SQL state must be archived together.
            Invoke-Checked 'docker' ($args+@('stop','--timeout','45','gateway','web','api','notifications'))
            if($Profile -eq 'Distributed'){Invoke-Checked 'docker' ($args+@('stop','--timeout','45','inventory','payments'))}
            $env:CF_BACKUP_ID=[Guid]::NewGuid().ToString('N')
            Invoke-Checked 'docker' ($args+@('--profile','tools','run','--rm','operator','backup'))
            Write-Output ('SQL COPY_ONLY backups verified: '+$env:CF_BACKUP_ID+'. Keep services stopped while archiving matching broker, key, private mail and material volumes; follow the recovery runbook.')
        }
        Snapshot {
            Invoke-Checked 'docker' ($args+@('stop','--timeout','45','gateway','web','api','notifications'))
            if($Profile -eq 'Distributed'){Invoke-Checked 'docker' ($args+@('stop','--timeout','45','inventory','payments'))}
            $json=& docker @args --profile tools run --rm operator snapshot
            if($LASTEXITCODE -ne 0){throw 'Quiesced SQL snapshot failed.'}
            $record=($json -join [Environment]::NewLine)|ConvertFrom-Json
            if($record.DeploymentId -cne $env:CF_EXPECTED_DEPLOYMENT_ID -or @($record.Owners).Count -lt 2){throw 'Incomplete owned SQL snapshot.'}
            $path=Join-Path $root ('artifacts/phase10/snapshot-'+[Guid]::NewGuid().ToString('N')+'.json')
            New-Item -ItemType Directory -Force (Split-Path $path -Parent)|Out-Null
            $record|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $path -Encoding UTF8
            Write-Output $path
        }
        Stats {
            $ids=& docker @args ps --quiet
            if($LASTEXITCODE -ne 0 -or -not $ids){throw 'No owned running containers to measure.'}
            $report=Join-Path $root ('artifacts/phase10/resources-'+[Guid]::NewGuid().ToString('N')+'.jsonl')
            New-Item -ItemType Directory -Force (Split-Path $report -Parent)|Out-Null
            & docker stats --no-stream --format '{{json .}}' @ids | Set-Content -LiteralPath $report -Encoding UTF8
            if($LASTEXITCODE -ne 0){throw 'Resource measurement failed.'}
            Write-Output $report
        }
    }
} finally {foreach($name in $names){[Environment]::SetEnvironmentVariable($name,$saved[$name],'Process')};Pop-Location}
