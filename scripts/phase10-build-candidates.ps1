#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('api','web','gateway','inventory','payments','notifications','operator')]
    [string[]]$Service
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$files=@{
    api='src/CommerceFlow.API/Dockerfile';web='src/CommerceFlow.Web/Dockerfile'
    gateway='src/CommerceFlow.Gateway/Dockerfile';inventory='src/CommerceFlow.Inventory.API/Dockerfile'
    payments='src/CommerceFlow.Payments.API/Dockerfile';notifications='src/CommerceFlow.Notifications.Worker/Dockerfile'
    operator='tools/CommerceFlow.Deployment/Dockerfile'
}
Push-Location $root
try {
    foreach($name in $Service){
        $output='artifacts/phase10/remediation/'+$name+'-audit'
        if(Test-Path $output){throw ('Retain existing evidence; inspect '+$output+' before another attempt.')}
        $memory=Get-CimInstance Win32_OperatingSystem
        if($memory.FreePhysicalMemory -lt 2*1024*1024){throw 'Require 2 GiB available host RAM; no next build started.'}
        $tag='commerceflow/'+$name+':phase10-remediation'
        # Original phase10-local tags and all running deployments remain intact.
        & docker build --progress plain -f $files[$name] -t $tag . *> ('artifacts/phase10/remediation/'+$name+'-build.log')
        if($LASTEXITCODE -ne 0){throw ($name+' candidate build failed; inspect retained log.')}
        $image=& docker image inspect $tag --format '{{.Id}}'
        if($LASTEXITCODE -ne 0 -or $image -cnotmatch '^sha256:[a-f0-9]{64}$'){throw 'Candidate image identity unavailable.'}
        & python scripts/phase10-audit-image.py $image $name $output *> ('artifacts/phase10/remediation/'+$name+'-audit.log')
        if($LASTEXITCODE -ne 0){throw ($name+' candidate scan did not pass; no next image started.')}
        Write-Output ($name+': candidate built and scanned; compatibility/promotion still pending.')
    }
} finally {Pop-Location}
