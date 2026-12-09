# Deploying to MonsterASP.NET (free trial) — unverified guide

> **Not verified.** The authoring environment had no internet access and no MonsterASP account, so none of the provider-specific
> facts below were checked and **no deployment was performed**. Confirm every item in your MonsterASP control panel first.

## 0. Before you start
* Use **fictional/demo data only** on the free trial unless your organization has explicitly authorized hosting real data there.
* In the MonsterASP panel, check: the **.NET versions offered** (this app targets `net10.0` – if only an older LTS is offered, change `TargetFramework` in `Directory.Build.props`, re-restore, rebuild and re-test), whether **MSSQL** is included, its **size limit**, **memory limit**, whether **always-on/background work** is available, and the supported **publish method** (Web Deploy, FTP, or file-manager ZIP).
* Do not assume Docker, server admin access, or `dotnet ef` on the host.

## 1. Create the site and database (panel)
1. Create a website; select the .NET runtime shown as supported.
2. Create an MSSQL database + user. Note the server host, database name, user and password.
3. Enable HTTPS for the site (the app uses secure cookies outside Development and redirects to HTTPS).

## 2. Build the schema
Preferred (works without server tooling): on your PC, after generating migrations (`./scripts/add-migration.ps1`):
```powershell
./scripts/idempotent-sql.ps1      # writes itam-schema.sql
```
Open the hosted DB in the panel's SQL tool (or SSMS if the host allows remote access) and run `itam-schema.sql`.
Set `Database:MigrateOnStartup=false` on the host after doing this (or leave `true`; the app then applies any pending migration at start, which needs `CREATE`/`ALTER` rights).

## 3. Publish
```powershell
./scripts/publish.ps1             # creates ./publish (framework-dependent, appsettings.Development.json removed)
```
Upload the **contents** of `./publish` (web root) via the method the panel supports (Web Deploy profile, FTP, or ZIP upload to the file manager).

## 4. Configure secrets on the host (never in the uploaded files)
Use the panel's environment-variable / app-settings feature if available:
```
ConnectionStrings__DefaultConnection = Server=<host>;Database=<db>;User Id=<user>;Password=<pwd>;TrustServerCertificate=True;Encrypt=True;MultipleActiveResultSets=true
Seed__SuperAdminEmail                = admin@yourcompany.example
Seed__SuperAdminPassword             = <strong one-time password>
Seed__DemoData                       = true     # trial only, fictional data
Seed__DemoUserPassword               = <strong password>
ASPNETCORE_ENVIRONMENT               = Production
```
If the panel has no environment-variable feature, create `appsettings.Production.json` **on the server** (see `src/ITAM.Web/appsettings.Production.template.json`), restrict its access, and keep it out of source control (`.gitignore` already excludes it).

## 5. First start
1. Browse to the site; the first request creates roles/reference data and the Super Admin.
2. Sign in, then **remove `Seed__SuperAdminPassword`** (and `Seed__DemoData` when not needed) and restart.
3. Verify: login/logout, create an asset, global search, import template, both themes, audit log page.

## 6. Operations
* Back up the database from the panel regularly (see README → Backup).
* Application logs: enable stdout logging in `web.config` temporarily if startup fails (`stdoutLogEnabled="true"`), then disable.
* If the free plan idles the app, the daily warranty job may not run; use *Notifications → Run warranty check now*.
* Staging files for imports use the OS temp folder; if it is not writable set `Import__StagingPath` to a writable path.
