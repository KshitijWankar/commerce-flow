. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'web-assets.ps1')
Push-Location (Join-Path $root 'src/CommerceFlow.Web')
try{
    if(Test-Path package-lock.json){& npm.cmd ci --ignore-scripts --no-fund}else{& npm.cmd install --ignore-scripts --no-fund}
    if($LASTEXITCODE -ne 0){throw 'Pinned browser asset restore failed.'}
    Copy-VerifiedSignalRAssets -WebRoot $PWD.Path -LicenseDirectory (Join-Path $root 'third-party/signalr/10.0.11')
}finally{Pop-Location}
