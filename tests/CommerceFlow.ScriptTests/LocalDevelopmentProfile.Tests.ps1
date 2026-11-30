#requires -Version 5.1
$ErrorActionPreference='Stop'
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
. (Join-Path $root 'scripts/local-development-helpers.ps1')
$count=0
function Check([bool]$Condition,[string]$Message){if(-not $Condition){throw $Message};$script:count++}
$c=@{Public=[pscustomobject]@{Workspace=$root;CoreConnection='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlow;Integrated Security=true';NotificationConnection='Server=(localdb)\MSSQLLocalDB;Database=CommerceFlowNotifications;Integrated Security=true';Issuer='CommerceFlow';Audience='CommerceFlow.ApiClients'};Secrets=[pscustomobject]@{Jwt=(New-CfLocalKey);Delivery=(New-CfLocalKey);Hint=(New-CfLocalKey);RedisPassword=(New-CfLocalKey)}}
# Real DPAPI/CLIXML profile upgrade; no SQL connections, account changes or Docker calls.
$profileDirectory=Join-Path $root ('artifacts/local-development/profile-contract-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($profileDirectory)
$profilePath=Join-Path $profileDirectory 'settings.clixml'
$secretJson=@{Jwt=$c.Secrets.Jwt;Delivery=$c.Secrets.Delivery;Hint=$c.Secrets.Hint;RabbitUser='synthetic-user';RabbitPassword='synthetic-broker-password';RedisPassword=$c.Secrets.RedisPassword}|ConvertTo-Json -Compress
$stored=[pscustomobject]@{Version=1;Workspace=$root;CoreConnection=($c.Public.CoreConnection+';Encrypt=True;TrustServerCertificate=True;Application Name=LocalDemo');NotificationConnection=($c.Public.NotificationConnection+';Encrypt=True;TrustServerCertificate=True');Issuer=$c.Public.Issuer;Audience=$c.Public.Audience;Secrets=(ConvertTo-SecureString $secretJson -AsPlainText -Force)}
Save-CfLocalSettings $stored $profilePath
$upgraded=Get-CfLocalSettings $root $profileDirectory
foreach($name in @('CoreConnection','NotificationConnection')){
    $parsed=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($upgraded.Public.$name)
    Check ($parsed.ShouldSerialize('Encrypt') -and -not $parsed.Encrypt) ('Explicit LocalDB opt-out missing for '+$name)
    Check ($parsed.IntegratedSecurity -and $parsed.DataSource -ieq '(localdb)\MSSQLLocalDB') ('LocalDB authentication changed for '+$name)
}
Check ($upgraded.Secrets.Jwt -ceq $c.Secrets.Jwt -and $upgraded.Secrets.Delivery -ceq $c.Secrets.Delivery -and $upgraded.Secrets.Hint -ceq $c.Secrets.Hint) 'Existing signing credentials were regenerated'
$persisted=Import-Clixml -LiteralPath $profilePath
Check ($persisted.Secrets -is [Security.SecureString] -and (ConvertFrom-CfLocalSecure $persisted.Secrets) -ceq $secretJson) 'Encrypted profile secret bundle changed'
Check ($persisted.Issuer -ceq $stored.Issuer -and $persisted.Audience -ceq $stored.Audience) 'JWT validation configuration changed'
$core=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($persisted.CoreConnection)
$notifications=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($persisted.NotificationConnection)
Check ($core.InitialCatalog -ceq 'CommerceFlow' -and $notifications.InitialCatalog -ceq 'CommerceFlowNotifications' -and $core.ApplicationName -ceq 'LocalDemo') 'Dataset or unrelated SQL options changed'
$api=Get-CfLocalRoleSettings $upgraded 'API';$worker=Get-CfLocalRoleSettings $upgraded 'Notifications.Worker'
Check ($api.ConnectionStrings__CommerceFlow -ceq $persisted.CoreConnection -and $worker.ConnectionStrings__Notifications -ceq $persisted.NotificationConnection) 'Migration/provisioning/host settings do not share the corrected profile'
$before=(Get-FileHash -LiteralPath $profilePath -Algorithm SHA256).Hash
[void](Get-CfLocalSettings $root $profileDirectory)
Check ((Get-FileHash -LiteralPath $profilePath -Algorithm SHA256).Hash -ceq $before) 'Repeated profile load unnecessarily changed settings'
Check (@(Get-ChildItem -LiteralPath $profileDirectory -Filter '*.tmp').Count -eq 0) 'Profile publication left temporary credentials behind'
Write-Host ($count.ToString()+' DPAPI profile persistence checks passed; no live SQL/provisioning implied.')
