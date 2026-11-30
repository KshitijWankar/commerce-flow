$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
Push-Location $root
try{
    $output=Join-Path $root 'artifacts/phase10/migrations';New-Item -ItemType Directory -Force $output|Out-Null
    foreach($entry in @(
        @('core','CommerceFlow.Infrastructure','CommerceFlow.API','CommerceFlowDbContext'),
        @('inventory','CommerceFlow.Inventory.Infrastructure','CommerceFlow.Inventory.API','InventoryDbContext'),
        @('payments','CommerceFlow.Payments.Infrastructure','CommerceFlow.Payments.API','PaymentsDbContext'),
        @('notifications','CommerceFlow.Notifications.Infrastructure','CommerceFlow.Notifications.Worker','NotificationDbContext'))){
        $common=@('--project',('src/'+$entry[1]),'--startup-project',('src/'+$entry[2]),'--context',$entry[3],'--no-build')
        & dotnet ef migrations has-pending-model-changes @common
        if($LASTEXITCODE -ne 0){throw 'Owner EF model differs from its migrations.'}
        & dotnet ef migrations script --idempotent --output (Join-Path $output ($entry[0]+'.sql')) @common
        if($LASTEXITCODE -ne 0){throw 'Owner migration artifact failed.'}
    }
    $files=@(Get-ChildItem -LiteralPath $output -Filter *.sql|ForEach-Object {@{File=$_.Name;Sha256=(Get-FileHash $_.FullName -Algorithm SHA256).Hash}})
    @{Files=$files;Commit=$env:GITHUB_SHA;AutomaticRuntimeMigration=$false}|ConvertTo-Json -Depth 4|Set-Content (Join-Path $output 'manifest.json') -Encoding UTF8
}finally{Pop-Location}
