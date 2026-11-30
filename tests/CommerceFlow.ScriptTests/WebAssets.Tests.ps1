$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/web-assets.ps1')
$web=Join-Path $root 'src/CommerceFlow.Web'
$licenses=Join-Path $root 'third-party/signalr/10.0.11'
$run=Join-Path $root ('artifacts/phase9/focused/web-assets-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $run|Out-Null
$cases=@()
Copy-VerifiedSignalRAssets -WebRoot $web -LicenseDirectory $licenses|Out-Null
$cases+='real-installed-dependency-and-authentic-license'
foreach($case in @('missing-license','changed-license','installed-version','locked-integrity','license-declaration','source-attribution')){
    $fixture=Join-Path $run $case;$dependency=Join-Path $fixture 'node_modules/@microsoft/signalr';$attribution=Join-Path $fixture 'reviewed-license'
    New-Item -ItemType Directory -Force (Join-Path $dependency 'dist/browser'),(Join-Path $dependency 'src'),$attribution|Out-Null
    foreach($name in @('package.json','package-lock.json')){Copy-Item -LiteralPath (Join-Path $web $name) -Destination (Join-Path $fixture $name)}
    foreach($name in @('package.json','src/HubConnection.ts','dist/browser/signalr.min.js')){Copy-Item -LiteralPath (Join-Path $web ('node_modules/@microsoft/signalr/'+$name)) -Destination (Join-Path $dependency $name)}
    Copy-Item -LiteralPath (Join-Path $licenses 'provenance.json') -Destination (Join-Path $attribution 'provenance.json')
    if($case -ne 'missing-license'){Copy-Item -LiteralPath (Join-Path $licenses 'LICENSE.txt') -Destination (Join-Path $attribution 'LICENSE.txt')}
    $expected=''
    switch($case){
        'missing-license'{$expected='upstream license file missing'}
        'changed-license'{Add-Content -LiteralPath (Join-Path $attribution 'LICENSE.txt') -Value 'tampered';$expected='checksum mismatch'}
        'installed-version'{$path=Join-Path $dependency 'package.json';$value=Get-Content $path -Raw|ConvertFrom-Json;$value.version='0.0.0';$value|ConvertTo-Json -Depth 12|Set-Content $path;$expected='attribution metadata'}
        'locked-integrity'{$path=Join-Path $fixture 'package-lock.json';$value=Get-Content $path -Raw;$proof=Get-Content (Join-Path $licenses 'provenance.json') -Raw|ConvertFrom-Json;$value.Replace($proof.integrity,'sha512-tampered')|Set-Content $path;$expected='attribution metadata'}
        'license-declaration'{$path=Join-Path $dependency 'package.json';$value=Get-Content $path -Raw|ConvertFrom-Json;$value.license='UNKNOWN';$value|ConvertTo-Json -Depth 12|Set-Content $path;$expected='attribution metadata'}
        'source-attribution'{Set-Content -LiteralPath (Join-Path $dependency 'src/HubConnection.ts') -Value '// unexpected attribution';$expected='source attribution'}
    }
    $failure=$null
    try{Copy-VerifiedSignalRAssets -WebRoot $fixture -LicenseDirectory $attribution|Out-Null}catch{$failure=$_}
    if(-not $failure -or $failure.Exception.Message -notmatch $expected){throw "Expected specific attribution rejection: $case"}
    if(Test-Path (Join-Path $fixture 'wwwroot/vendor/signalr/signalr.min.js')){throw "Rejected dependency published an asset: $case"}
    $cases+=$case
}
@{Passed=$true;Cases=$cases;Count=$cases.Count;Evidence='Real installed dependency and isolated negative attribution fixtures'}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $run 'verification.json') -Encoding UTF8
Write-Output ('Web asset attribution checks passed: '+$cases.Count+'/'+$cases.Count+'. Evidence: '+$run)
