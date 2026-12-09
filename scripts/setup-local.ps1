<#
 One-time local setup (Windows, PowerShell 7+ or Windows PowerShell).
 - restores, builds, stores secrets in .NET user-secrets (never in files), creates the DB, optionally seeds fictional demo data.
 Usage:  ./scripts/setup-local.ps1 [-Demo]
#>
param([switch]$Demo)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

function New-StrongPassword {
  $chars = (48..57) + (65..90) + (97..122)
  $core = -join (1..16 | ForEach-Object { [char]($chars | Get-Random) })
  return "Aa1!" + $core
}

dotnet --version
dotnet restore ITAM.sln
dotnet build ITAM.sln -c Debug --no-restore

$web = 'src/ITAM.Web'
$adminEmail = 'admin@itam.local'
$adminPassword = New-StrongPassword
dotnet user-secrets set "Seed:SuperAdminEmail" $adminEmail --project $web | Out-Null
dotnet user-secrets set "Seed:SuperAdminPassword" $adminPassword --project $web | Out-Null
if ($Demo) {
  $demoPassword = New-StrongPassword
  dotnet user-secrets set "Seed:DemoData" "true" --project $web | Out-Null
  dotnet user-secrets set "Seed:DemoUserPassword" $demoPassword --project $web | Out-Null
}

# Create the schema. If you generated migrations (see README) this applies them; otherwise the app creates the schema on first start.
$hasMigrations = Test-Path "$web/Migrations"
if ($hasMigrations) { dotnet ef database update --project src/ITAM.Web --startup-project src/ITAM.Web }

Write-Host ""
Write-Host "Setup complete." -ForegroundColor Green
Write-Host "Super Admin login : $adminEmail"
Write-Host "Super Admin password (shown once, store it safely): $adminPassword"
if ($Demo) { Write-Host "Demo users password (all demo users): $demoPassword"; Write-Host "Demo users: org.admin@, netops.admin@, netops.editor@, netops.viewer@, secops.admin@, sysvirt.editor@, crossteam.viewer@  (all @demo.example.test)" }
Write-Host "Run: dotnet run --project src/ITAM.Web   (then open the https URL it prints)"
