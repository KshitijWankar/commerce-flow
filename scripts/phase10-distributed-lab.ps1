#requires -Version 5.1
[CmdletBinding()]
param([ValidateSet('Initialize','Start','Resume','Browser','Snapshot','Backup','Stop')][string]$Action)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$pointer=Join-Path $root '.local/phase10-distributed-current.json'
Push-Location $root
try {
    if($Action -eq 'Initialize'){
        if(Test-Path $pointer){throw 'An isolated lab checkpoint already exists; resume it rather than replacing its state.'}
        $id=[Guid]::NewGuid().ToString('N')
        $lab=@{Project=('commerceflow-acceptance-'+$id);StateDirectory=('.local/phase10-distributed-'+$id);RunId=$id;Profile='Distributed';SecurityGate='BLOCKED';IsolatedVerificationOnly=$true}
        & dotnet tools/CommerceFlow.Deployment/bin/Debug/net10.0/CommerceFlow.Deployment.dll initialize (Join-Path $root $lab.StateDirectory)
        if($LASTEXITCODE -ne 0){throw 'Private lab initialization failed.'}
        $identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
        & icacls.exe (Join-Path $root $lab.StateDirectory) /inheritance:r /grant:r ($identity+':(OI)(CI)F') | Out-Null
        if($LASTEXITCODE -ne 0){throw 'Private lab ACL failed.'}
        $pin=(Get-Content infra/compose/images.json -Raw|ConvertFrom-Json).Images.sqlObserved
        [IO.File]::WriteAllText((Join-Path $root ($lab.StateDirectory+'/sql-image.txt')),$pin)
        $output=Join-Path $root ('artifacts/phase10/distributed-'+$id)
        New-Item -ItemType Directory $output|Out-Null
        $records=@()
        foreach($service in @('api','web','gateway','inventory','payments','notifications','operator')){
            $reference='commerceflow/'+$service+':phase10-local'
            $image=& docker image inspect $reference --format '{{.Id}}'
            if($LASTEXITCODE -ne 0 -or $image -cnotmatch '^sha256:[a-f0-9]{64}$'){throw 'Existing deployment image missing; no build/pull fallback is permitted.'}
            $records+=@{Service=$service;Reference=$reference;ImageId=$image}
        }
        @{SecurityGate='BLOCKED';Promoted=$false;IsolatedVerificationOnly=$true;Images=$records}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $output 'existing-images.json') -Encoding UTF8
        $lab|ConvertTo-Json|Set-Content $pointer -Encoding UTF8
        Write-Output ('New isolated Distributed lab: '+$lab.Project)
        return
    }
    $lab=Get-Content $pointer -Raw|ConvertFrom-Json
    if($lab.Project -cnotmatch '^commerceflow-acceptance-[a-f0-9]{32}$' -or $lab.Profile -cne 'Distributed' -or $lab.SecurityGate -cne 'BLOCKED'){throw 'Expected the isolated verification checkpoint with blocked security gate.'}
    $output=Join-Path $root ('artifacts/phase10/distributed-'+$lab.RunId)
    $records=Get-Content (Join-Path $output 'existing-images.json') -Raw|ConvertFrom-Json
    foreach($image in $records.Images){
        $actual=& docker image inspect $image.Reference --format '{{.Id}}'
        if($LASTEXITCODE -ne 0 -or $actual -cne $image.ImageId){throw 'Recorded deployment image changed; refuse mixed-image verification.'}
    }
    function Deploy([string]$Operation){
        & ./scripts/deploy-phase10.ps1 -Action $Operation -Profile Distributed -Project $lab.Project -StateDirectory $lab.StateDirectory -AcceptanceFixture
        if(-not $?){throw ('Isolated '+$Operation+' failed.')}
    }
    switch($Action){
        Start {
            $memory=Get-CimInstance Win32_OperatingSystem
            if($memory.FreePhysicalMemory -lt 2*1024*1024){throw 'Require 2 GiB host headroom before the Distributed lab starts.'}
            Deploy Prepare
            Deploy Migrate
            Deploy Seed
            Deploy Up
            Deploy Stats
        }
        Browser {
            $memory=Get-CimInstance Win32_OperatingSystem
            if($memory.FreePhysicalMemory -lt 2*1024*1024){throw 'Require 2 GiB additional host headroom before the browser starts.'}
            & ./scripts/phase10-packaged-browser.ps1 -Project $lab.Project -StateDirectory $lab.StateDirectory -Profile Distributed -TrustAcceptanceCa
            if(-not $?){throw 'Packaged Distributed browser verification failed.'}
        }
        Resume {Deploy Up}
        Snapshot {Deploy Snapshot}
        Backup {Deploy Backup}
        Stop {Deploy Stop}
    }
}finally{Pop-Location}
