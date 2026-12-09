using ITAM.Domain;
using ITAM.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ITAM.Infrastructure.Data;

public static class DbInitializer
{
    private static readonly (string Category, string[] Types)[] CategoryCatalog =
    {
        ("Router", new[] { "Edge Router", "Core Router", "Branch Router" }),
        ("Switch", new[] { "Core Switch", "Distribution Switch", "Access Switch" }),
        ("Firewall", new[] { "Perimeter Firewall", "Internal Firewall" }),
        ("Wireless LAN Controller", Array.Empty<string>()),
        ("Access Point", new[] { "Indoor AP", "Outdoor AP" }),
        ("Load Balancer", new[] { "Hardware LB", "Virtual LB" }),
        ("Web Application Firewall", Array.Empty<string>()),
        ("VPN Gateway", Array.Empty<string>()),
        ("Physical Server", new[] { "Rack Server", "Blade Server", "Tower Server" }),
        ("Virtual Machine", new[] { "Linux VM", "Windows VM" }),
        ("Hypervisor", new[] { "ESXi Host", "Hyper-V Host", "KVM Host" }),
        ("Storage", new[] { "SAN", "NAS", "Backup Appliance" }),
        ("SIEM", Array.Empty<string>()),
        ("IDS", Array.Empty<string>()),
        ("IPS", Array.Empty<string>()),
        ("NAC", Array.Empty<string>()),
        ("Proxy Server", Array.Empty<string>()),
        ("Desktop", Array.Empty<string>()),
        ("Laptop", Array.Empty<string>()),
        ("Monitor", Array.Empty<string>()),
        ("Printer", Array.Empty<string>()),
        ("UPS", Array.Empty<string>()),
        ("PDU", Array.Empty<string>()),
    };

    private static readonly string[] DefaultHiddenFromOtherTeams = { "EmployeeId", "Notes", "DocumentationUrl", "OsFirmwareVersion" };

    public static async Task InitializeAsync(IServiceProvider sp, IConfiguration cfg, ILogger log, CancellationToken ct = default)
    {
        var db = sp.GetRequiredService<AppDbContext>();

        if (cfg.GetValue("Database:MigrateOnStartup", true))
        {
            if (db.Database.GetMigrations().Any()) await db.Database.MigrateAsync(ct);
            else
            {
                log.LogWarning("No EF migrations found in the assembly - creating schema with EnsureCreated. Generate migrations with 'dotnet ef migrations add InitialCreate' for production.");
                await db.Database.EnsureCreatedAsync(ct);
            }
        }

        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var r in AppRoles.All)
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole(r));

        // settings defaults
        var existingKeys = await db.SystemSettings.Select(s => s.Key).ToListAsync(ct);
        foreach (var kv in SettingKeys.Defaults.Where(d => !existingKeys.Contains(d.Key)))
            db.SystemSettings.Add(new SystemSetting { Key = kv.Key, Value = kv.Value });

        // field visibility rules
        var rules = await db.FieldVisibilityRules.Select(r => r.FieldName).ToListAsync(ct);
        foreach (var f in AssetFieldCatalog.Sensitive.Where(f => !rules.Contains(f)))
            db.FieldVisibilityRules.Add(new FieldVisibilityRule { FieldName = f, VisibleToCrossTeam = !DefaultHiddenFromOtherTeams.Contains(f) });

        // categories & types
        var cats = await db.AssetCategories.Include(c => c.Types).ToListAsync(ct);
        var order = 0;
        foreach (var (name, types) in CategoryCatalog)
        {
            order++;
            var cat = cats.FirstOrDefault(c => c.Name == name);
            if (cat == null) { cat = new AssetCategory { Name = name, SortOrder = order }; db.AssetCategories.Add(cat); }
            foreach (var t in types.Where(t => !cat.Types.Any(x => x.Name == t))) cat.Types.Add(new AssetType { Name = t });
        }
        await db.SaveChangesAsync(ct);

        await EnsureSuperAdminAsync(sp, cfg, log);

        if (cfg.GetValue("Seed:DemoData", false) && !await db.Teams.AnyAsync(ct))
        {
            log.LogWarning("Seeding FICTIONAL demo data (Seed:DemoData=true). Never enable this with real data.");
            await DemoDataSeeder.SeedAsync(sp, cfg, log, ct);
        }
    }

    private static async Task EnsureSuperAdminAsync(IServiceProvider sp, IConfiguration cfg, ILogger log)
    {
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await users.GetUsersInRoleAsync(AppRoles.SuperAdmin)).Count > 0) return;

        var email = cfg["Seed:SuperAdminEmail"];
        var password = cfg["Seed:SuperAdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            log.LogWarning("No Super Admin exists and Seed:SuperAdminEmail / Seed:SuperAdminPassword are not configured. Set them via user-secrets or environment variables and restart.");
            return;
        }
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = "Super Administrator", IsActive = true };
        var res = await users.CreateAsync(user, password);
        if (!res.Succeeded)
        {
            log.LogError("Could not create the Super Admin: {Errors}", string.Join("; ", res.Errors.Select(e => e.Description)));
            return;
        }
        await users.AddToRoleAsync(user, AppRoles.SuperAdmin);
        log.LogInformation("Super Admin '{Email}' created. Remove Seed:SuperAdminPassword from configuration now.", email);
    }
}
