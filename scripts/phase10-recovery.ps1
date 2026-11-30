#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateSet('Archive','RestoreVolumes','CheckManifest')][string]$Action,
    [Parameter(Mandatory=$true)][string]$Project,
    [Parameter(Mandatory=$true)][string]$BackupDirectory
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$backup=[IO.Path]::GetFullPath((Join-Path $root $BackupDirectory))
$allowed=Join-Path $root '.local/phase10-backups'
if(-not $backup.StartsWith($allowed+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Recovery archives must stay under .local/phase10-backups.'}
if($Project -cnotmatch '^commerceflow-(demo(-distributed)?|acceptance-[a-f0-9]{32}|restore-[a-f0-9]{32})$'){throw 'Expected a specifically owned CommerceFlow project.'}
function Checked([string[]]$Arguments){& docker @Arguments;if($LASTEXITCODE -ne 0){throw 'Owned Docker recovery operation failed.'}}
$helper='mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:aac50ceef10391e78a899e3d2ccd00bbafa2dcb56ccf4586cbccf00edb84fc21'
if($Action -eq 'Archive'){
    if(Test-Path -LiteralPath $backup){throw 'Never overwrite a recovery archive.'}
    $running=& docker ps --filter ('label=com.docker.compose.project='+$Project) --format '{{.ID}}'
    if($LASTEXITCODE -ne 0 -or $running){throw 'Stop every owned container, including SQL and broker, before a cold volume archive.'}
    $volumes=& docker volume ls --filter ('label=com.docker.compose.project='+$Project) --format '{{.Name}}'
    if($LASTEXITCODE -ne 0 -or -not $volumes){throw 'No owned persistent volumes found.'}
    New-Item -ItemType Directory -Path $backup -Force|Out-Null
    if($env:OS -eq 'Windows_NT'){
        $identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
        & icacls.exe $backup /inheritance:r /grant:r ($identity+':(OI)(CI)F')|Out-Null
        if($LASTEXITCODE -ne 0){throw 'Private backup ACL could not be established.'}
    }else{[IO.File]::SetUnixFileMode($backup,[IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite -bor [IO.UnixFileMode]::UserExecute)}
    $records=@()
    foreach($volume in $volumes){
        $labels=(& docker volume inspect $volume --format '{{json .Labels}}')|ConvertFrom-Json
        if($LASTEXITCODE -ne 0 -or $labels.'com.docker.compose.project' -cne $Project){throw 'Volume owner mismatch.'}
        $logical=[string]$labels.'com.docker.compose.volume'
        if($logical -cnotmatch '^(sql-data|sql-backups|broker-data|private-mail|(api|web|gateway|inventory|payments|notifications)-keys|(api|web|gateway|inventory|payments|notifications|sql|redis|rabbitmq|operator)-material)$'){throw 'Unexpected volume; refusing unreviewed archive scope.'}
        $filename=$logical+'.tar.gz'
        Checked @('run','--rm','--network','none','--read-only','--user','0:0','--mount',('type=volume,source='+$volume+',target=/data,readonly'),'--mount',('type=bind,source='+$backup+',target=/backup'),$helper,'tar','-czpf',('/backup/'+$filename),'-C','/data','.')
        $records+=@{Volume=$logical;File=$filename;Sha256=(Get-FileHash -LiteralPath (Join-Path $backup $filename) -Algorithm SHA256).Hash}
    }
    if(@($records|Where-Object Volume -eq 'sql-data').Count -ne 1 -or @($records|Where-Object Volume -eq 'api-keys').Count -ne 1){throw 'SQL and key-ring recovery coverage is incomplete.'}
    @{SourceProject=$Project;Kind='QuiescedColdVolumeSnapshot';Helper=$helper;Volumes=$records;CreatedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');FinancialInvariantsCompared=$false}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $backup 'manifest.json') -Encoding UTF8
    Write-Output 'Private cold snapshot written. Retain the original .local deployment directory, compatible image manifest and release configuration separately.'
    return
}
$manifest=Get-Content -LiteralPath (Join-Path $backup 'manifest.json') -Raw|ConvertFrom-Json
if($manifest.Kind -cne 'QuiescedColdVolumeSnapshot' -or @($manifest.Volumes).Count -lt 3){throw 'Unsupported or incomplete backup manifest.'}
foreach($record in $manifest.Volumes){
    if($record.Volume -cnotmatch '^[a-z][a-z0-9-]+$' -or $record.File -cne ($record.Volume+'.tar.gz')){throw 'Unsafe archive filename.'}
    if((Get-FileHash -LiteralPath (Join-Path $backup $record.File) -Algorithm SHA256).Hash -cne $record.Sha256){throw 'Archive checksum mismatch.'}
}
if($Action -eq 'CheckManifest'){Write-Output 'Archive hashes match; this is not yet a restore/invariant verification.';return}
if($Project -cnotmatch '^commerceflow-restore-[a-f0-9]{32}$' -or $Project -ceq $manifest.SourceProject){throw 'Restore only into a new uniquely named restore project.'}
$containers=& docker ps -a --filter ('label=com.docker.compose.project='+$Project) --format '{{.ID}}'
if($LASTEXITCODE -ne 0 -or $containers){throw 'Restore target already contains containers.'}
$volumes=& docker volume ls --filter ('label=com.docker.compose.project='+$Project) --format '{{.Name}}'
if($LASTEXITCODE -ne 0 -or $volumes){throw 'Restore target already contains volumes.'}
foreach($record in $manifest.Volumes){
    $name=$Project+'_'+$record.Volume
    $existing=& docker volume ls --filter ('name=^'+$name+'$') --format '{{.Name}}'
    if($LASTEXITCODE -ne 0 -or $existing){throw 'A destination volume name is already present.'}
}
foreach($record in $manifest.Volumes){
    $name=$Project+'_'+$record.Volume
    Checked @('volume','create','--label',('com.docker.compose.project='+$Project),'--label',('com.docker.compose.volume='+$record.Volume),$name)
    Checked @('run','--rm','--network','none','--read-only','--user','0:0','--mount',('type=volume,source='+$name+',target=/data'),'--mount',('type=bind,source='+$backup+',target=/backup,readonly'),$helper,'tar','-xzpf',('/backup/'+$record.File),'-C','/data')
}
Write-Output 'New isolated volumes restored. Run Verify with the matching profile, state and immutable release; compare persisted business invariants before admitting traffic.'
