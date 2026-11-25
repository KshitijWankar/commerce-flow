$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$previousHome=$env:DOTNET_CLI_HOME
$previousPackages=$env:NUGET_PACKAGES
try {
    $env:DOTNET_CLI_HOME=Join-Path $root '.local'
    $env:NUGET_PACKAGES=Join-Path $root '.local/packages'
    $directory=Join-Path $root '.local/identity-bootstrap'
    New-Item -ItemType Directory -Force $directory | Out-Null
    @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.AspNetCore.Identity.EntityFrameworkCore" Version="10.0.15" />
    <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.0.15" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="10.0.15" />
  </ItemGroup>
</Project>
'@ | Set-Content (Join-Path $directory 'Packages.csproj') -Encoding UTF8
    dotnet restore (Join-Path $directory 'Packages.csproj') --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE -ne 0) { throw 'Identity package restore failed.' }
} finally { $env:DOTNET_CLI_HOME=$previousHome; $env:NUGET_PACKAGES=$previousPackages }

