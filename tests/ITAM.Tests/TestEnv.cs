using ITAM.Domain;
using ITAM.Infrastructure;
using ITAM.Infrastructure.Data;
using ITAM.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace ITAM.Tests;

public sealed class FakeUser : ICurrentUserContext
{
    public string? UserId { get; set; } = "u-test";
    public string? UserName { get; set; } = "tester@example.test";
    public string? IpAddress => "127.0.0.1";
    public bool IsAuthenticated => true;
    public List<string> RoleList { get; } = new();
    public IReadOnlyCollection<string> Roles => RoleList;
}

/// <summary>In-memory service graph for unit tests. Each Assets()/Import() call builds fresh scoped services (fresh access scope).</summary>
public sealed class TestEnv : IDisposable
{
    public FakeUser User { get; } = new();
    public AppDbContext Db { get; }
    public IMemoryCache Cache { get; } = new MemoryCache(new MemoryCacheOptions());
    public string StagingDir { get; } = Path.Combine(Path.GetTempPath(), "itam-test-" + Guid.NewGuid().ToString("N"));

    public int TeamA, TeamB, CategoryId, VendorId, LocationId, DataCenterId, RackId;

    public TestEnv()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        Db = new AppDbContext(opts, User);
    }

    public SettingsService Settings => new(Db, Cache);
    public AccessService Access() => new(Db, User, Settings);
    public AuditService Audit() => new(Db, User);
    public AssetIdGenerator Ids() => new(Db, Settings);

    public AssetService Assets()
    {
        var settings = Settings;
        return new AssetService(Db, Access(), settings, Ids(), Audit(), new NotificationService(Db, settings), User);
    }

    public ImportExportService Import()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Import:StagingPath"] = StagingDir }).Build();
        return new ImportExportService(Db, Access(), Settings, Ids(), Audit(), User, cfg);
    }

    public async Task SeedAsync()
    {
        var cat = new AssetCategory { Name = "Switch" };
        cat.Types.Add(new AssetType { Name = "Core Switch" });
        var a = new Team { Name = "Team A", Code = "AAA" };
        var b = new Team { Name = "Team B", Code = "BBB" };
        var v = new Vendor { Name = "Cisco" };
        var loc = new Location { Name = "HQ", Building = "Tower A" };
        var dc = new DataCenter { Name = "DC1" };
        Db.AddRange(cat, a, b, v, loc, dc);
        await Db.SaveChangesAsync();
        var rack = new Rack { DataCenterId = dc.Id, Name = "R01", TotalUnits = 42 };
        Db.Racks.Add(rack);
        await Db.SaveChangesAsync();
        TeamA = a.Id; TeamB = b.Id; CategoryId = cat.Id; VendorId = v.Id; LocationId = loc.Id; DataCenterId = dc.Id; RackId = rack.Id;
    }

    /// <summary>Acts as the given user: role + team memberships.</summary>
    public async Task ActAsync(string role, params int[] teamIds)
    {
        User.UserId = "u-" + role + "-" + string.Join("-", teamIds);
        User.UserName = role + "@example.test";
        User.RoleList.Clear();
        User.RoleList.Add(role);
        foreach (var t in teamIds)
            if (!await Db.UserTeams.AnyAsync(x => x.UserId == User.UserId && x.TeamId == t))
                Db.UserTeams.Add(new UserTeam { UserId = User.UserId, TeamId = t });
        // UserTeam.User is a required navigation; for the in-memory provider we only need the keys.
        await Db.SaveChangesAsync();
    }

    public AssetInput NewInput(int teamId, string name = "Core-SW-01") => new()
    {
        Name = name, CategoryId = CategoryId, TeamId = teamId, IPv4Address = "10.0.0.1", SerialNumber = "SN-" + name,
        OwnerName = "Jane Doe", EmployeeId = "E100", Notes = "secret note"
    };

    public void Dispose()
    {
        Db.Dispose();
        try { if (Directory.Exists(StagingDir)) Directory.Delete(StagingDir, true); } catch (IOException) { }
    }
}
