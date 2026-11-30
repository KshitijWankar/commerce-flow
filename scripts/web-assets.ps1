# Validate all attribution inputs before publishing either browser asset.
function Copy-VerifiedSignalRAssets([string]$WebRoot,[string]$LicenseDirectory) {
    $source=Join-Path $WebRoot 'node_modules/@microsoft/signalr'
    $installed=Get-Content -LiteralPath (Join-Path $source 'package.json') -Raw|ConvertFrom-Json
    $declared=Get-Content -LiteralPath (Join-Path $WebRoot 'package.json') -Raw|ConvertFrom-Json
    # npm lockfile v3 has an empty root key, rejected by Windows PowerShell 5.1 ConvertFrom-Json.
    # Node parses the complete lockfile and returns only this dependency's metadata.
    $lockMetadata=& node -p "JSON.stringify(require(process.argv[1]).packages['node_modules/@microsoft/signalr'])" (Join-Path $WebRoot 'package-lock.json')
    if($LASTEXITCODE -ne 0){throw 'Cannot read locked SignalR dependency metadata.'}
    $locked=$lockMetadata|ConvertFrom-Json
    $provenance=Get-Content -LiteralPath (Join-Path $LicenseDirectory 'provenance.json') -Raw|ConvertFrom-Json
    if($installed.name -cne '@microsoft/signalr' -or $provenance.package -cne $installed.name -or
       $installed.version -cne $declared.dependencies.'@microsoft/signalr' -or
       $installed.version -cne $locked.version -or $installed.version -cne $provenance.version -or
       $installed.license -cne 'MIT' -or $locked.license -cne 'MIT' -or $provenance.license -cne 'MIT' -or
       $installed.repository.url -cne $provenance.repository -or $locked.integrity -cne $provenance.integrity -or
       $provenance.source -cne ('https://raw.githubusercontent.com/dotnet/aspnetcore/v'+$installed.version+'/LICENSE.txt')) {
        throw 'SignalR attribution metadata must match the exact installed, declared and locked dependency. Review its upstream license before upgrading.'
    }
    $license=Join-Path $LicenseDirectory 'LICENSE.txt'
    if(-not(Test-Path -LiteralPath $license -PathType Leaf)){throw 'SignalR reviewed upstream license file missing.'}
    # Git may check out CRLF. Verify canonical license text, without changing its words.
    $text=[IO.File]::ReadAllText($license).Replace("`r`n","`n")
    $sha=[Security.Cryptography.SHA256]::Create()
    try{$hash=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))).Replace('-','')}
    finally{$sha.Dispose()}
    if($hash -cne $provenance.licenseSha256){throw 'SignalR upstream license checksum mismatch.'}
    $javascript=Join-Path $source 'dist/browser/signalr.min.js'
    if(-not(Test-Path -LiteralPath $javascript -PathType Leaf)){throw 'SignalR browser bundle missing.'}
    # This release omits a full LICENSE from npm; its installed source still declares MIT.
    $header=Get-Content -LiteralPath (Join-Path $source 'src/HubConnection.ts') -TotalCount 2
    if(($header -join "`n") -notmatch 'The \.NET Foundation licenses this file to you under the MIT license\.') {
        throw 'Installed SignalR source attribution does not match the reviewed upstream license.'
    }
    $destination=Join-Path $WebRoot 'wwwroot/vendor/signalr'
    New-Item -ItemType Directory -Force $destination|Out-Null
    Copy-Item -LiteralPath $license -Destination (Join-Path $destination 'LICENSE.txt')
    Copy-Item -LiteralPath $javascript -Destination (Join-Path $destination 'signalr.min.js')
    foreach($pair in @(@($license,'LICENSE.txt'),@($javascript,'signalr.min.js'))){
        if((Get-FileHash -LiteralPath $pair[0] -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath (Join-Path $destination $pair[1]) -Algorithm SHA256).Hash){throw 'SignalR published asset checksum mismatch.'}
    }
    Write-Output ('Verified SignalR '+$installed.version+' browser bundle and authentic upstream MIT license.')
}
