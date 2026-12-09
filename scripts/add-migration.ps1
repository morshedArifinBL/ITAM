# Generates the EF Core migration for the current model. Run once after cloning and again after every model change.
param([string]$Name = 'InitialCreate')
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
dotnet tool restore 2>$null
if (-not (Get-Command dotnet-ef -ErrorAction SilentlyContinue)) { dotnet tool install --global dotnet-ef }
dotnet ef migrations add $Name --project src/ITAM.Web --startup-project src/ITAM.Web --output-dir Migrations
dotnet ef database update --project src/ITAM.Web --startup-project src/ITAM.Web
