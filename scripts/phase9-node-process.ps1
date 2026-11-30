. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
# Own the live process handle before observing HasExited. Windows PowerShell 5.1
# Start-Process may otherwise return a Process that later has no cached exit code.
function Start-P9NodeTestProcess([string]$Root,[string]$ReportDirectory,[string[]]$Arguments) {
    $requested=[DateTimeOffset]::UtcNow.ToString('O')
    $process=Start-Process -FilePath 'node' -ArgumentList $Arguments -WorkingDirectory $Root -PassThru @p10Window -RedirectStandardOutput (Join-Path $ReportDirectory 'feature-browser.tap') -RedirectStandardError (Join-Path $ReportDirectory 'feature-browser.error.log')
    try{
        [void]$process.Handle
        @{ProcessId=$process.Id;Executable='node';StartRequestedAtUtc=$requested;HandleRetainedBeforePolling=$true;PowerShellVersion=$PSVersionTable.PSVersion.ToString();ClrVersion=[Environment]::Version.ToString();ExitCodeSource='System.Diagnostics.Process.ExitCode'}|ConvertTo-Json|Set-Content (Join-Path $ReportDirectory 'node-process-start.json') -Encoding UTF8
        return $process
    }catch{
        try{if(-not $process.HasExited){$process.Kill();$process.WaitForExit(5000)|Out-Null}}finally{$process.Dispose()}
        throw
    }
}
function Assert-P9NodeExitCode([object]$ExitCode) {
    # Do not cast null to int: that would turn unknown evidence into a false zero.
    if($null -eq $ExitCode -or $ExitCode -isnot [int]){throw 'Node process exit code is unavailable; successful TAP is insufficient.'}
    if($ExitCode -ne 0){throw ('Node process failed with exit code '+$ExitCode+'; inspect node-process.json and private stdout/stderr.')}
}
function Complete-P9NodeTestProcess([System.Diagnostics.Process]$Process,[string]$ReportDirectory) {
    if(-not $Process.HasExited){throw 'Cannot accept a running Node test process.'}
    # Drain asynchronous stdout/stderr redirection before measuring output or
    # reading final exit status. Called only after the bounded control loop.
    $Process.WaitForExit()
    $code=$Process.ExitCode
    $exitTime=$null
    try{$exitTime=$Process.ExitTime.ToUniversalTime().ToString('O')}catch{}
    $evidence=@{ProcessId=$Process.Id;Executable='node';HasExited=$Process.HasExited;ExitCode=$code;ExitCodeKnown=($null -ne $code -and $code -is [int]);ExitTimeUtc=$exitTime;ObservedAtUtc=[DateTimeOffset]::UtcNow.ToString('O');HandleRetainedBeforePolling=$true;ExitCodeSource='System.Diagnostics.Process.ExitCode';PowerShellVersion=$PSVersionTable.PSVersion.ToString();ClrVersion=[Environment]::Version.ToString()}
    foreach($entry in @(@('StandardOutput','feature-browser.tap'),@('StandardError','feature-browser.error.log'))){
        $file=Get-Item -LiteralPath (Join-Path $ReportDirectory $entry[1])
        $evidence[$entry[0]]=@{File=$entry[1];Bytes=$file.Length;Sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash}
    }
    # Never include environment, credentials, token/cookie values, command text
    # or raw browser error output in the process diagnostic.
    $evidence|ConvertTo-Json -Depth 4|Set-Content (Join-Path $ReportDirectory 'node-process.json') -Encoding UTF8
    Assert-P9NodeExitCode -ExitCode $code
    return [pscustomobject]$evidence
}
