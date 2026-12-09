# Produces a framework-dependent publish folder ready to upload to MonsterASP.NET (see docs/DEPLOY-MONSTERASP.md).
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
if (Test-Path ./publish) { Remove-Item ./publish -Recurse -Force }
dotnet publish src/ITAM.Web/ITAM.Web.csproj -c Release -o ./publish --no-self-contained
Remove-Item ./publish/appsettings.Development.json -ErrorAction SilentlyContinue
Write-Host "Published to ./publish  - upload its contents, then set the connection string and Seed__ values on the host (never inside the ZIP)." -ForegroundColor Green
