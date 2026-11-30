# Shared by existing verification entry points; Windows remains the default backend.
$p10Window=@{}
if($env:OS -eq 'Windows_NT'){$p10Window.WindowStyle='Hidden'}else{Set-Alias -Name npm.cmd -Value npm -Scope Script}
function Test-P10ListeningPort([int]$Port){
    @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object {$_.Port -eq $Port}).Count -gt 0
}
function New-P10TestConnection([string]$Database){
    if($Database -cnotmatch '^CommerceFlow(Distributed|Inventory|Payments|Notifications|Upgrade)?(Browser|Phase9)?Tests?_[a-f0-9]{32}$' -and
       $Database -cnotmatch '^CommerceFlow(Distributed|Inventory|Payments|Notifications)?(Browser|Phase9)_[a-f0-9]{32}$'){throw 'Only generated browser fixture database names are allowed.'}
    if(-not $env:CF_TEST_SQL_CONNECTION_FILE){return "Server=(localdb)\MSSQLLocalDB;Database=$Database;Integrated Security=true;Encrypt=true;TrustServerCertificate=true"}
    # Validate the server-side run marker again before any migration/cleanup.
    & dotnet (Join-Path $PSScriptRoot '../tools/CommerceFlow.Deployment/bin/Debug/net10.0/CommerceFlow.Deployment.dll') check-fixture
    if($LASTEXITCODE -ne 0){throw 'Container SQL fixture identity validation failed.'}
    $builder=New-Object System.Data.Common.DbConnectionStringBuilder
    $builder.ConnectionString=[IO.File]::ReadAllText($env:CF_TEST_SQL_CONNECTION_FILE).Trim()
    if($builder['Initial Catalog'] -ne 'master'){throw 'Fixture template must name master.'}
    $builder['Initial Catalog']=$Database
    return $builder.ConnectionString
}

function Assert-P10FixtureServer {
    if($env:CF_TEST_SQL_CONNECTION_FILE){
        & dotnet (Join-Path $PSScriptRoot '../tools/CommerceFlow.Deployment/bin/Debug/net10.0/CommerceFlow.Deployment.dll') check-fixture
        if($LASTEXITCODE -ne 0){throw 'SQL fixture server identity changed; refusing cleanup.'}
    }
}

function Get-P10DeploymentNetwork([string]$Project,[string]$Profile){
    $octet=if($Project -match '^commerceflow-acceptance-([a-f0-9]{32})$'){112+([Convert]::ToInt32($Matches[1].Substring(0,2),16)%100)}
    elseif($Project -match '^commerceflow-restore-([a-f0-9]{32})$'){12+([Convert]::ToInt32($Matches[1].Substring(0,2),16)%90)}
    elseif($Profile -eq 'Distributed'){109}else{108}
    return @{Subnet=('172.30.'+$octet+'.0/24');Gateway=('172.30.'+$octet+'.10')}
}
