# ITAM – Centralized IT Asset & Infrastructure Management

ASP.NET Core MVC (.NET 10) · EF Core · SQL Server · ASP.NET Core Identity · Razor · Bootstrap 5.
One deployable web app, one central SQL Server database, no Docker/Redis/paid APIs.

> ## ⚠️ Verification status — please read first
> This source tree was **written without access to a .NET SDK, NuGet, SQL Server or a browser** (the authoring sandbox had none).
> It has therefore **never been compiled, run, or tested**, and **no EF Core migration files have been generated**.
> The unit/integration tests in `tests/` are written but **have not been executed**. Treat the first `dotnet build` as the real test:
> expect a small number of compile/Razor errors to fix. See *First-run checklist* below and *Known limitations* at the end.

## What is included

| Module | Where |
|---|---|
| Dashboard (role-aware stats, charts, warranty, critical, recent) | `HomeController`, `DashboardService`, `Views/Shared/_Dashboard` |
| Teams (create/edit/deactivate, members, team dashboard) | `TeamsController` |
| Asset management (all fields, categories/types, custom fields, configurable required fields) | `AssetsController`, `AssetService`, `AssetInput` |
| **Global search** (partial, case-insensitive, multi-term + filters, sort, paging, DB-side, access- and field-masked) | `SearchController`, `AssetService.SearchAsync` |
| Asset details (all sections, history, relationships, transfers, custom fields) | `Views/Assets/Details` |
| Locations, data centers, racks (capacity, overlap checks, rack elevation) | `FacilitiesController` |
| Relationships / dependency mapping | `AssetService.AddRelationshipAsync` |
| Ownership transfer (approver, notes, full history, notifications) | `AssetService.TransferAsync` |
| CSV/Excel import (template, preview, row validation, duplicates, error report, no overwrite) and export (team/org permissions) | `ImportExportService` |
| Audit log (automatic before/after diffs, security events, immutable) | `AppDbContext.SaveChangesAsync`, `AuditController` |
| Reports (inventory, team, warranty, maintenance, missing info, critical, lifecycle; CSV) + in-app notifications + daily warranty/maintenance job | `ReportService`, `NotificationService`, `WarrantyMonitorService` |
| Users & roles, lockout, password reset, profile, preferences | `UsersController`, `AccountController` |
| Settings (branding/logo, asset-ID format, required fields, categories, custom fields, vendors, field visibility, global-discovery switch) | `SettingsController` |
| Light/dark theme (CSS variables, saved in profile + localStorage, no flash) | `wwwroot/css/site.css`, `_Layout.cshtml`, `site.js` |

Solution layout: `src/ITAM.Domain` (entities) · `src/ITAM.Infrastructure` (EF, services, seeding) · `src/ITAM.Web` (MVC UI) · `tests/ITAM.Tests`.

## Roles & authorization (enforced server-side)

| Role | Sees | Can change |
|---|---|---|
| Super Admin / Organization Admin | everything, unmasked | everything (only Super Admin can create/modify Super Admins) |
| Team Admin | own team(s) unmasked; other teams masked only if cross-team enabled | own team's assets, delete, transfer out, team details/members |
| Team Editor | own team(s) | add/edit own team's assets, relationships, import |
| Viewer | own team(s) | read-only; may export own team |
| Cross-Team Viewer | every team's assets, **sensitive fields masked** | nothing; no export |

Every controller action checks role attributes **and** the resource (team) in the service layer; unauthorized records return 404 (no existence leak). Field-level visibility for other teams is configurable under *Settings → Field visibility*; hidden fields are also excluded from cross-team search matching.
Optional switch: *Settings → Let every signed-in user search across all teams* (masked fields still apply).

## Prerequisites (Windows)

1. **.NET 10 SDK** – <https://dotnet.microsoft.com/download/dotnet/10.0> (`dotnet --version` must print 10.x).
2. **SQL Server LocalDB** (installed with Visual Studio's "ASP.NET and web development"/"Data storage" workload) **or SQL Server Express**:
   * LocalDB check: `sqllocaldb info` should list `MSSQLLocalDB`; if not, install *SQL Server Express LocalDB* from the SQL Server Express installer ("Custom" → LocalDB).
   * Express: install SQL Server Express, then use connection string `Server=.\SQLEXPRESS;Database=ITAM_Dev;Trusted_Connection=True;TrustServerCertificate=True` (put it in user-secrets: `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<value>" --project src/ITAM.Web`).
3. `dotnet tool install --global dotnet-ef`

## Run locally (exact commands)

```powershell
git clone <your repo> ; cd ITAM            # or unzip the project
./scripts/setup-local.ps1 -Demo            # restore, build, creates secrets (random passwords printed once), enables FICTIONAL demo data
./scripts/add-migration.ps1                # generates Migrations/InitialCreate and creates the LocalDB database
dotnet run --project src/ITAM.Web          # open the https URL printed in the console
dotnet test ITAM.sln                       # unit + integration tests (in-memory provider)
```
Manual equivalent:
```powershell
dotnet restore ITAM.sln
dotnet build ITAM.sln -c Release
dotnet user-secrets set "Seed:SuperAdminEmail" "you@yourco.example" --project src/ITAM.Web
dotnet user-secrets set "Seed:SuperAdminPassword" "<12+ chars, upper, lower, digit, symbol>" --project src/ITAM.Web
dotnet ef migrations add InitialCreate --project src/ITAM.Web --startup-project src/ITAM.Web --output-dir Migrations
dotnet ef database update --project src/ITAM.Web --startup-project src/ITAM.Web
dotnet run --project src/ITAM.Web
```
Secure Super Admin creation: on startup, if no Super Admin exists **and** `Seed:SuperAdminEmail`/`Seed:SuperAdminPassword` are configured (user-secrets or environment variables – never committed), the account is created. Remove the password setting afterwards. Passwords require 12+ chars with upper/lower/digit/symbol; accounts lock for 15 min after 5 failures.
If no migrations exist the app falls back to `EnsureCreated` (fine for a throw-away dev DB, **not** for production).

Demo data (`Seed:DemoData=true`, only when the DB has no teams): 8 teams, ~144 assets, 2 data centers/12 racks, relationships, one transfer, and 7 demo users (`org.admin@`, `netops.admin@`, `netops.editor@`, `netops.viewer@`, `secops.admin@`, `sysvirt.editor@`, `crossteam.viewer@` — all `@demo.example.test`, password = `Seed:DemoUserPassword`). All fictional.

## Configuration keys

| Key | Purpose |
|---|---|
| `ConnectionStrings:DefaultConnection` | SQL Server connection (secrets/env var only) |
| `Database:MigrateOnStartup` | apply migrations at start (default `true`) |
| `Seed:SuperAdminEmail`, `Seed:SuperAdminPassword` | first admin (remove password afterwards) |
| `Seed:DemoData`, `Seed:DemoUserPassword` | fictional demo data (never with real data) |
| `Email:*` | optional SMTP for password-reset email; without it, reset links are logged and admins can issue links in *Users → Edit* |
| `Import:StagingPath` | where import previews are staged (default: OS temp folder) |

Environment-variable form uses `__`, e.g. `ConnectionStrings__DefaultConnection`.

## First-run checklist (because nothing was compiled)

1. `dotnet build ITAM.sln` – fix any compile errors (most likely candidates: package versions in the `.csproj` files, an EF API signature, a Razor typo).
2. `./scripts/add-migration.ps1` – review the generated migration; confirm the `AssetNumbers` sequence and indexes exist.
3. `dotnet test` – investigate failures. The tests that use `EF.Functions.Like(..., escape)` on the **InMemory** provider (search tests) are the most likely to need adjustment; the SQL Server provider is the real target.
4. Log in, walk every sidebar page in **both themes**, and run an import with the template.
5. Create a few users with each role and verify the matrix above manually (the integration tests cover the main boundaries).

## Publishing / MonsterASP.NET

See **docs/DEPLOY-MONSTERASP.md** (nothing in it has been verified against a real MonsterASP account).

## Backup & restore recommendations

* Back up the SQL database daily (host panel backup or `BACKUP DATABASE`/exported `.bak`), keep ≥ 7 daily + 4 weekly copies, test a restore quarterly.
* The audit log is append-only at the application layer; for stronger guarantees also `DENY UPDATE, DELETE ON dbo.AuditLogs` to the application DB user (the app only needs INSERT/SELECT there).
* Data-protection keys (auth cookies) are stored in the database, so cookies survive app-pool recycles; restoring an old backup may sign users out.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `ConnectionStrings:DefaultConnection is not configured` | set it in user-secrets / environment / host config |
| Cannot connect to `(localdb)\MSSQLLocalDB` | `sqllocaldb start MSSQLLocalDB`; or use Express |
| Login impossible, no admin | set `Seed:SuperAdmin*` and restart (only runs if no Super Admin exists) |
| `Invalid object name 'AspNetUsers'` | database not created – run migrations |
| Password-reset email not arriving | configure `Email:*` or use *Users → Edit → Generate password reset link* |
| Theme flickers/wrong theme | clear `localStorage` keys `itam-theme`; the profile value wins when signed in |
| Bootstrap looks unstyled | page loads Bootstrap from jsDelivr (needs internet) – vendor the files into `wwwroot/lib` for offline use |

## Known limitations (honest list)

* **Not compiled, run, or tested** (see top). No migration files are committed; generate them as above.
* MonsterASP.NET: supported .NET version, MSSQL size/edition limits, memory limits and publish method were **not verified** (no network access). Check the host panel before deploying; if .NET 10 is not offered, you need to retarget (`Directory.Build.props`) or use a self-contained publish if the host allows it.
* Bootstrap is loaded from a CDN **without SRI hashes**; add `integrity` attributes or self-host.
* No Content-Security-Policy header (inline theme bootstrap script); standard hardening headers are set.
* Audit rows for newly created entities are written in a second `SaveChanges` call (not in the same transaction as the change).
* Audit "before/after" shows foreign keys as ids (e.g. `TeamId: 3 → 4`); transfers are logged additionally with readable team names. Custom field value edits are not diffed in the audit log.
* Asset import: unknown vendors/types are errors (not auto-created); a single import is limited to 5000 rows / 5 MB; staged previews live in the temp folder for 2 days.
* In-app notifications are delivered by a background job that only runs while the app process is alive (shared hosting may idle the app; admins can trigger *Run warranty check now*).
* Email uses `System.Net.Mail.SmtpClient`; configure only a trusted SMTP relay.
* The relationship picker uses typed Asset IDs with suggestions (no graph visualisation, by design).
* UI/UX has not been looked at in a browser; no screenshots exist. Accessibility was considered (labels, contrast tokens, keyboard `/` for search) but not audited.
