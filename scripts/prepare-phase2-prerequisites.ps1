# Run from ordinary Windows PowerShell if the agent session cannot reach NuGet/LocalDB.
# Prepares prerequisites only; does not apply migrations or change application data.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$previousCliHome = $env:DOTNET_CLI_HOME
$previousPackages = $env:NUGET_PACKAGES
$bootstrap = Join-Path $root '.local/ef-bootstrap'
try {
    $env:DOTNET_CLI_HOME = Join-Path $root '.local'
    $env:NUGET_PACKAGES = Join-Path $root '.local/packages'
    New-Item -ItemType Directory -Force $bootstrap | Out-Null
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="10.0.15" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" Version="10.0.15" />
  </ItemGroup>
</Project>
'@ | Set-Content (Join-Path $bootstrap 'Prerequisites.csproj') -Encoding UTF8
    dotnet restore (Join-Path $bootstrap 'Prerequisites.csproj')
    if ($LASTEXITCODE -ne 0) { throw 'EF restore failed. Check NuGet connectivity.' }
    SqlLocalDB info MSSQLLocalDB
    if ($LASTEXITCODE -ne 0) { throw 'LocalDB instance is inaccessible.' }
    sqlcmd -S '(localdb)\MSSQLLocalDB' -E -l 5 -Q 'SELECT @@VERSION AS Version'
    if ($LASTEXITCODE -ne 0) { throw 'LocalDB connection failed. Check instance state and Windows authentication.' }
    Write-Output 'EF packages restored and LocalDB query succeeded.'
}
finally {
    $env:DOTNET_CLI_HOME = $previousCliHome
    $env:NUGET_PACKAGES = $previousPackages
}


