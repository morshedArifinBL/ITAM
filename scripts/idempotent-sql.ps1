# Generates a SQL script of all migrations (use this to build the schema on hosts where you cannot run 'dotnet ef').
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
dotnet ef migrations script --idempotent --project src/ITAM.Web --startup-project src/ITAM.Web --output ./itam-schema.sql
Write-Host "Wrote itam-schema.sql - run it in the MonsterASP MSSQL web console / SSMS against the hosted database."
