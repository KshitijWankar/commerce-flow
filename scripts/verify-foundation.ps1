$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$logPath = Join-Path $root '.local'
New-Item -ItemType Directory -Force $logPath | Out-Null
$processes = @()
$previousLocalAppData = $env:LOCALAPPDATA
$env:LOCALAPPDATA = Join-Path $logPath 'smoke-profile'
New-Item -ItemType Directory -Force $env:LOCALAPPDATA | Out-Null
try {
    foreach ($hostName in @('API', 'Web')) {
        $port = if ($hostName -eq 'API') { 15262 } else { 15196 }
        $dll = Join-Path $root "src/CommerceFlow.$hostName/bin/Debug/net10.0/CommerceFlow.$hostName.dll"
        $processes += Start-Process dotnet -ArgumentList @($dll, '--urls', "http://127.0.0.1:$port", '--environment', 'Development', '--Logging:EventLog:LogLevel:Default', 'None') -WorkingDirectory (Split-Path $dll) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$logPath/$hostName.stdout.log" -RedirectStandardError "$logPath/$hostName.stderr.log"
        $url = if ($hostName -eq 'API') { "http://127.0.0.1:$port/health/live" } else { "http://127.0.0.1:$port/" }
        $response = $null
        for ($attempt = 0; $attempt -lt 15; $attempt++) {
            try { $response = Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 12; break }
            catch { Start-Sleep -Milliseconds 300 }
        }
        if ($null -eq $response -or $response.StatusCode -ne 200) { throw "$hostName did not respond successfully" }
        if ($hostName -eq 'API' -and $response.Content -ne 'Healthy') { throw 'Unexpected health response' }
        if ($hostName -eq 'Web' -and $response.Content -notmatch 'CommerceFlow') { throw 'Unexpected Web response' }
        Write-Output "$hostName smoke check passed: HTTP 200"
    }
}
finally {
    $env:LOCALAPPDATA = $previousLocalAppData
    foreach ($process in $processes) {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id }
    }
}



