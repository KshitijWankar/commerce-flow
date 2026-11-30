$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'phase10-portability.ps1')
Push-Location $root
try{
    $out=Join-Path $root 'artifacts/phase10/audits';New-Item -ItemType Directory -Force $out|Out-Null
    $audit=& dotnet package list --project CommerceFlow.sln --vulnerable --include-transitive --no-restore --format json --output-version 1
    if($LASTEXITCODE -ne 0){throw 'NuGet audit failed.'}
    $text=$audit -join [Environment]::NewLine;$text|Set-Content (Join-Path $out 'nuget.json') -Encoding UTF8
    $parsed=$text|ConvertFrom-Json
    $expected=[regex]::Matches([IO.File]::ReadAllText((Join-Path $root 'CommerceFlow.sln')),'(?m)^Project\([^\r\n]+\.csproj"').Count
    if(@($parsed.projects).Count -ne $expected -or $parsed.logs -or $parsed.problems){throw 'NuGet audit coverage or diagnostics are incomplete.'}
    foreach($project in $parsed.projects){foreach($framework in $project.frameworks){foreach($package in @($framework.topLevelPackages)+@($framework.transitivePackages)){if($package -and $package.vulnerabilities){throw 'Known vulnerable NuGet package.'}}}}
    foreach($item in @(@('web','src/CommerceFlow.Web'),@('browser','tests/CommerceFlow.BrowserTests'))){
        $json=& npm.cmd audit --prefix $item[1] --json --include=dev --audit-level=low
        $code=$LASTEXITCODE;$json -join [Environment]::NewLine|Set-Content (Join-Path $out ($item[0]+'.json')) -Encoding UTF8
        $result=($json -join [Environment]::NewLine)|ConvertFrom-Json
        if($code -ne 0 -or $result.error -or $null -eq $result.metadata.vulnerabilities.total -or $result.metadata.vulnerabilities.total -ne 0){throw 'npm audit is not clean.'}
    }
    @{Passed=$true;NuGetProjects=$expected;NpmProjects=2;KnownReportedVulnerabilities=0;CompletedAtUtc=[DateTimeOffset]::UtcNow.ToString('O')}|ConvertTo-Json|Set-Content (Join-Path $out 'summary.json') -Encoding UTF8
}finally{Pop-Location}
