using ITAM.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ITAM.Infrastructure.Services;

namespace ITAM.Infrastructure.Data;

/// <summary>Creates entirely fictional development data (example.test domains, RFC1918 addresses).</summary>
public static class DemoDataSeeder
{
    private sealed record Spec(string Category, string Prefix, bool Racked, int U, (string Vendor, string Model)[] Models);

    private static readonly Dictionary<string, Spec> Specs = new()
    {
        ["Router"] = new("Router", "RTR", true, 1, new[] { ("Cisco", "ISR4451"), ("Juniper", "MX204") }),
        ["Switch"] = new("Switch", "SW", true, 1, new[] { ("Cisco", "C9300-48P"), ("Aruba", "6300M"), ("Juniper", "EX4400") }),
        ["Firewall"] = new("Firewall", "FW", true, 2, new[] { ("Palo Alto", "PA-3430"), ("Fortinet", "FG-200F") }),
        ["Wireless LAN Controller"] = new("Wireless LAN Controller", "WLC", true, 1, new[] { ("Cisco", "C9800-40"), ("Aruba", "7210") }),
        ["Access Point"] = new("Access Point", "AP", false, 0, new[] { ("Aruba", "AP-535"), ("Cisco", "C9120AXI") }),
        ["Load Balancer"] = new("Load Balancer", "LB", true, 2, new[] { ("F5", "BIG-IP i5800"), ("Citrix", "ADC MPX 5901") }),
        ["Web Application Firewall"] = new("Web Application Firewall", "WAF", true, 1, new[] { ("F5", "Adv-WAF"), ("Imperva", "X2500") }),
        ["VPN Gateway"] = new("VPN Gateway", "VPN", true, 1, new[] { ("Palo Alto", "GlobalProtect GW"), ("Fortinet", "FG-100F") }),
        ["Physical Server"] = new("Physical Server", "SRV", true, 2, new[] { ("Dell", "PowerEdge R750"), ("HPE", "ProLiant DL380 Gen10"), ("Lenovo", "SR650 V2") }),
        ["Virtual Machine"] = new("Virtual Machine", "VM", false, 0, new[] { ("VMware", "Virtual Hardware v19") }),
        ["Hypervisor"] = new("Hypervisor", "ESX", true, 2, new[] { ("Dell", "PowerEdge R760"), ("HPE", "ProLiant DL385 Gen10+") }),
        ["Storage"] = new("Storage", "STO", true, 4, new[] { ("NetApp", "AFF A250"), ("Dell", "PowerStore 500T") }),
        ["SIEM"] = new("SIEM", "SIEM", true, 2, new[] { ("Splunk", "Enterprise Node"), ("IBM", "QRadar 3128") }),
        ["IDS"] = new("IDS", "IDS", true, 1, new[] { ("Cisco", "Firepower 2110") }),
        ["IPS"] = new("IPS", "IPS", true, 1, new[] { ("Cisco", "Firepower 2130") }),
        ["NAC"] = new("NAC", "NAC", true, 1, new[] { ("Cisco", "ISE-3715") }),
        ["Proxy Server"] = new("Proxy Server", "PRX", true, 1, new[] { ("Broadcom", "ProxySG S400") }),
        ["Desktop"] = new("Desktop", "PC", false, 0, new[] { ("Dell", "OptiPlex 7090"), ("HP", "EliteDesk 800 G6") }),
        ["Laptop"] = new("Laptop", "LT", false, 0, new[] { ("Lenovo", "ThinkPad T14"), ("Dell", "Latitude 7420") }),
        ["Monitor"] = new("Monitor", "MON", false, 0, new[] { ("Dell", "U2723QE"), ("HP", "E24 G5") }),
        ["Printer"] = new("Printer", "PRT", false, 0, new[] { ("HP", "LaserJet M507"), ("Canon", "imageRUNNER 2630") }),
        ["UPS"] = new("UPS", "UPS", true, 3, new[] { ("APC", "Smart-UPS SRT 5000"), ("Eaton", "9PX 6000") }),
        ["PDU"] = new("PDU", "PDU", true, 1, new[] { ("APC", "AP8853"), ("Raritan", "PX3-5190") }),
    };

    private static readonly (string Code, string Name, string Dept, string Lead, string[] Cats)[] Teams =
    {
        ("NETOPS", "Network Operations", "Infrastructure", "Amira Rahman", new[] { "Router", "Switch", "Wireless LAN Controller", "Access Point", "Load Balancer", "VPN Gateway" }),
        ("SECOPS", "Security Operations", "Information Security", "Daniel Okafor", new[] { "Firewall", "Web Application Firewall", "SIEM", "IDS", "IPS", "NAC", "Proxy Server" }),
        ("SYSVIRT", "Server & Virtualization", "Infrastructure", "Priya Nair", new[] { "Physical Server", "Hypervisor", "Virtual Machine" }),
        ("STORAGE", "Storage & Backup", "Infrastructure", "Lucas Meyer", new[] { "Storage" }),
        ("EUC", "End User Computing", "Service Desk", "Sofia Alvarez", new[] { "Desktop", "Laptop", "Monitor", "Printer" }),
        ("CLOUD", "Cloud Platform", "Engineering", "Kenji Watanabe", new[] { "Virtual Machine", "Load Balancer" }),
        ("DBSVC", "Database Services", "Engineering", "Hannah Schmidt", new[] { "Physical Server", "Virtual Machine" }),
        ("FACIT", "Facilities IT", "Operations", "Omar Haddad", new[] { "UPS", "PDU" }),
    };

    private static readonly string[] Owners = { "Alex Morgan", "Bianca Rossi", "Chen Wei", "Dmitri Volkov", "Elena Petrova", "Farid Karimi", "Grace Liu", "Hugo Martin", "Imani Brooks", "Jonas Berg", "Keiko Tanaka", "Liam O'Connor" };

    public static async Task SeedAsync(IServiceProvider sp, IConfiguration cfg, ILogger log, CancellationToken ct)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var ids = sp.GetRequiredService<IAssetIdGenerator>();
        var rng = new Random(42);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // reference data
        foreach (var v in new[] { "Cisco", "Juniper", "Palo Alto", "Fortinet", "Aruba", "F5", "Citrix", "Imperva", "Dell", "HPE", "Lenovo", "VMware", "NetApp", "Splunk", "IBM", "Broadcom", "HP", "Canon", "APC", "Eaton", "Raritan" })
            db.Vendors.Add(new Vendor { Name = v });
        var locations = new[]
        {
            new Location { Name = "HQ - Tower A", Building = "Tower A", City = "Metropolis", Country = "Exampleland", Address = "1 Example Street" },
            new Location { Name = "HQ - Tower B", Building = "Tower B", City = "Metropolis", Country = "Exampleland", Address = "3 Example Street" },
            new Location { Name = "Regional Office", Building = "Main", City = "Springfield", Country = "Exampleland", Address = "22 Sample Avenue" },
        };
        db.Locations.AddRange(locations);
        var dcs = new[]
        {
            new DataCenter { Name = "Primary DC", Code = "DC1", Tier = "Tier III", Location = locations[0] },
            new DataCenter { Name = "Disaster Recovery DC", Code = "DC2", Tier = "Tier III", Location = locations[2] },
        };
        db.DataCenters.AddRange(dcs);
        foreach (var dc in dcs)
            for (var i = 1; i <= 6; i++)
                db.Racks.Add(new Rack { DataCenter = dc, Name = $"R{i:00}", RackNumber = $"{dc.Code}-{i:00}", Row = i <= 3 ? "A" : "B", TotalUnits = 42 });
        var teams = Teams.Select(t => new Team { Code = t.Code, Name = t.Name, Department = t.Dept, LeadName = t.Lead, Email = t.Code.ToLower() + "@example.test", Description = $"{t.Name} team (fictional)" }).ToList();
        db.Teams.AddRange(teams);
        await db.SaveChangesAsync(ct);

        var vendors = await db.Vendors.ToDictionaryAsync(v => v.Name, ct);
        var cats = await db.AssetCategories.Include(c => c.Types).ToDictionaryAsync(c => c.Name, ct);
        var racks = await db.Racks.OrderBy(r => r.DataCenterId).ThenBy(r => r.Name).ToListAsync(ct);
        var cursor = racks.ToDictionary(r => r.Id, _ => 1);
        var assets = new List<Asset>();

        for (var ti = 0; ti < Teams.Length; ti++)
        {
            var (code, _, _, _, catNames) = Teams[ti];
            var team = teams[ti];
            for (var n = 0; n < 18; n++)
            {
                var spec = Specs[catNames[n % catNames.Length]];
                var cat = cats[spec.Category];
                var (vendor, model) = spec.Models[rng.Next(spec.Models.Length)];
                var location = locations[rng.Next(locations.Length)];
                var name = $"{spec.Prefix}-{code}-{n + 1:00}";
                var purchase = today.AddDays(-rng.Next(100, 2300));
                var warranty = purchase.AddYears(rng.Next(0, 3) == 0 ? 5 : 3);
                if (n % 6 == 0) warranty = today.AddDays(rng.Next(-30, 85)); // populate the warranty widgets
                var a = new Asset
                {
                    AssetId = await ids.NextAsync(ct), Name = name, Hostname = name.ToLower() + ".corp.example.test",
                    AssetTag = $"TAG-{ti + 1}{n + 1:000}", Category = cat, Team = team,
                    Type = cat.Types.Count > 0 ? cat.Types.ElementAt(rng.Next(cat.Types.Count)) : null,
                    Vendor = vendors[vendor], ModelNumber = model,
                    SerialNumber = $"{vendor[..Math.Min(3, vendor.Length)].ToUpper()}{rng.Next(100000, 999999)}{(char)('A' + rng.Next(26))}",
                    MacAddress = string.Join(":", Enumerable.Range(0, 6).Select(_ => rng.Next(256).ToString("X2"))),
                    IPv4Address = $"10.{ti + 1}.{rng.Next(0, 255)}.{rng.Next(2, 254)}",
                    OwnerName = Owners[rng.Next(Owners.Length)], EmployeeId = $"E{rng.Next(1000, 9999)}",
                    ResponsibleContact = team.Email, Location = location, Floor = rng.Next(1, 12).ToString(), Room = $"{rng.Next(1, 20)}{(char)('A' + rng.Next(4))}",
                    Status = n % 11 == 0 ? AssetStatus.Faulty : n % 7 == 0 ? AssetStatus.InMaintenance : n % 13 == 0 ? AssetStatus.InStock : AssetStatus.Active,
                    Criticality = (Criticality)rng.Next(0, 4), Environment = (DeploymentEnvironment)(rng.Next(0, 10) < 6 ? 0 : rng.Next(1, 5)),
                    OsFirmwareVersion = $"{rng.Next(1, 20)}.{rng.Next(0, 9)}.{rng.Next(0, 9)}", PurchaseDate = purchase, WarrantyExpiration = warranty,
                    Supplier = "Example Supplies Ltd", DocumentationUrl = $"https://docs.example.test/{name.ToLower()}",
                    Notes = "Fictional demo asset.",
                    LastMaintenanceDate = today.AddDays(-rng.Next(10, 300)), NextMaintenanceDate = n % 5 == 0 ? today.AddDays(rng.Next(-5, 40)) : today.AddDays(rng.Next(60, 300))
                };
                if (a.Status == AssetStatus.InStock) a.Criticality = Criticality.Low;
                if (spec.Racked)
                {
                    var rack = racks.FirstOrDefault(r => cursor[r.Id] + spec.U - 1 <= r.TotalUnits && (rng.Next(3) == 0 || true));
                    if (rack != null)
                    {
                        a.Rack = rack; a.DataCenterId = rack.DataCenterId;
                        a.RackUnitPosition = cursor[rack.Id]; a.RackUnitSize = spec.U;
                        cursor[rack.Id] += spec.U + (rng.Next(0, 3) == 0 ? 1 : 0);
                        a.Location = null; a.LocationId = null; a.Floor = null; a.Room = null;
                    }
                }
                assets.Add(a);
            }
        }
        db.Assets.AddRange(assets);
        await db.SaveChangesAsync(ct);

        // relationships
        string TeamOf(Asset a) => a.Team.Code;
        var hyp = assets.Where(a => a.Category.Name == "Hypervisor").ToList();
        var sw = assets.Where(a => a.Category.Name == "Switch").ToList();
        foreach (var vm in assets.Where(a => a.Category.Name == "Virtual Machine"))
            if (hyp.Count > 0) db.AssetRelationships.Add(new AssetRelationship { SourceAsset = vm, TargetAsset = hyp[rng.Next(hyp.Count)], Type = RelationshipType.RunsOn });
        foreach (var x in assets.Where(a => a.Category.Name is "Firewall" or "Physical Server" or "Hypervisor" or "Load Balancer" or "Storage"))
            if (sw.Count > 0) db.AssetRelationships.Add(new AssetRelationship { SourceAsset = x, TargetAsset = sw[rng.Next(sw.Count)], Type = RelationshipType.ConnectedTo });
        var ups = assets.Where(a => a.Category.Name == "UPS").ToList();
        foreach (var x in assets.Where(a => a.Category.Name == "Physical Server").Take(6))
            if (ups.Count > 0) db.AssetRelationships.Add(new AssetRelationship { SourceAsset = x, TargetAsset = ups[rng.Next(ups.Count)], Type = RelationshipType.PoweredBy });

        // one historical transfer
        var moved = assets.First(a => a.Category.Name == "Laptop");
        var euc = teams.First(t => t.Code == "EUC"); var fac = teams.First(t => t.Code == "FACIT");
        db.AssetTransfers.Add(new AssetTransfer { Asset = moved, FromTeam = fac, ToTeam = euc, TransferredByName = "system (demo)", ApprovedByName = "Omar Haddad", Notes = "Demo: laptop returned to End User Computing.", TransferredAtUtc = DateTime.UtcNow.AddDays(-40) });
        moved.Team = euc;
        await db.SaveChangesAsync(ct);

        // demo users
        var password = cfg["Seed:DemoUserPassword"];
        if (string.IsNullOrWhiteSpace(password)) { log.LogWarning("Seed:DemoUserPassword not set - demo users were not created."); return; }
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        async Task Make(string email, string full, string role, params string[] teamCodes)
        {
            var u = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = full, IsActive = true };
            var r = await um.CreateAsync(u, password);
            if (!r.Succeeded) { log.LogError("Demo user {Email}: {Err}", email, string.Join("; ", r.Errors.Select(e => e.Description))); return; }
            await um.AddToRoleAsync(u, role);
            foreach (var c in teamCodes) db.UserTeams.Add(new UserTeam { UserId = u.Id, TeamId = teams.First(t => t.Code == c).Id });
            await db.SaveChangesAsync(ct);
        }
        await Make("org.admin@demo.example.test", "Olivia Admin", AppRoles.OrgAdmin);
        await Make("netops.admin@demo.example.test", "Noah NetOps", AppRoles.TeamAdmin, "NETOPS");
        await Make("netops.editor@demo.example.test", "Nina Editor", AppRoles.TeamEditor, "NETOPS");
        await Make("netops.viewer@demo.example.test", "Nico Viewer", AppRoles.Viewer, "NETOPS");
        await Make("secops.admin@demo.example.test", "Sara SecOps", AppRoles.TeamAdmin, "SECOPS");
        await Make("sysvirt.editor@demo.example.test", "Sam Virt", AppRoles.TeamEditor, "SYSVIRT");
        await Make("crossteam.viewer@demo.example.test", "Cleo CrossTeam", AppRoles.CrossTeamViewer);
        log.LogInformation("Demo data created: {Teams} teams, {Assets} assets, 7 demo users.", teams.Count, assets.Count);
    }
}
