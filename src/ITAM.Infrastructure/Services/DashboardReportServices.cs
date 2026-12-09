using ITAM.Domain;
using ITAM.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace ITAM.Infrastructure.Services;

public sealed class DashboardService : IDashboardService
{
    private readonly AppDbContext _db;
    private readonly IAccessService _access;
    private readonly ISettingsService _settings;

    public DashboardService(AppDbContext db, IAccessService access, ISettingsService settings) { _db = db; _access = access; _settings = settings; }

    public async Task<DashboardData> GetAsync(int? teamId = null, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var hidden = await _settings.GetHiddenFieldsAsync(ct);
        var data = new DashboardData();
        IQueryable<Asset> visible = _db.Assets.AsNoTracking();
        bool org = false;

        if (teamId != null)
        {
            if (!scope.CanView(teamId.Value)) return data;
            var tid = teamId.Value;
            visible = visible.Where(a => a.TeamId == tid);
            data.ScopeLabel = await _db.Teams.Where(t => t.Id == tid).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? "Team";
            data.TotalTeams = 1;
        }
        else if (scope.IsAdmin || scope.IsCrossTeamViewer)
        {
            org = true;
            data.ScopeLabel = "Organization";
            data.TotalTeams = await _db.Teams.CountAsync(t => t.IsActive, ct);
        }
        else
        {
            var ids = scope.TeamIds.ToArray();
            visible = visible.Where(a => ids.Contains(a.TeamId));
            data.ScopeLabel = ids.Length == 1 ? "My team" : "My teams";
            data.TotalTeams = ids.Length;
        }

        var active = visible.Where(a => a.Status != AssetStatus.Retired);
        data.TotalAssets = await active.CountAsync(ct);
        data.TotalCategories = await _db.AssetCategories.CountAsync(c => c.IsActive, ct);
        data.CriticalCount = await active.CountAsync(a => a.Criticality == Criticality.Critical, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var d30 = today.AddDays(30); var d60 = today.AddDays(60); var d90 = today.AddDays(90);
        data.WarrantyExpired = await active.CountAsync(a => a.WarrantyExpiration != null && a.WarrantyExpiration < today, ct);
        data.Warranty30 = await active.CountAsync(a => a.WarrantyExpiration != null && a.WarrantyExpiration >= today && a.WarrantyExpiration <= d30, ct);
        data.Warranty60 = await active.CountAsync(a => a.WarrantyExpiration != null && a.WarrantyExpiration > d30 && a.WarrantyExpiration <= d60, ct);
        data.Warranty90 = await active.CountAsync(a => a.WarrantyExpiration != null && a.WarrantyExpiration > d60 && a.WarrantyExpiration <= d90, ct);

        var byTeam = await active.GroupBy(a => a.Team.Name).Select(g => new { Label = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(10).ToListAsync(ct);
        data.ByTeam = byTeam.Select(x => new CountItem(x.Label, x.Count)).ToList();

        var byCat = await active.GroupBy(a => a.Category.Name).Select(g => new { Label = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(10).ToListAsync(ct);
        data.ByCategory = byCat.Select(x => new CountItem(x.Label, x.Count)).ToList();

        var byLoc = await active.GroupBy(a => a.Location != null ? a.Location.Name : "Unassigned").Select(g => new { Label = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(10).ToListAsync(ct);
        data.ByLocation = byLoc.Select(x => new CountItem(x.Label, x.Count)).ToList();

        var byStatus = await visible.GroupBy(a => a.Status).Select(g => new { Label = g.Key, Count = g.Count() }).ToListAsync(ct);
        data.ByStatus = byStatus.OrderBy(x => x.Label).Select(x => new CountItem(EnumText.Label(x.Label), x.Count)).ToList();

        data.RecentlyAdded = await active.OrderByDescending(a => a.CreatedAtUtc).Take(8).Select(AssetProjections.ListItem).ToListAsync(ct);
        data.RecentlyUpdated = await active.Where(a => a.ModifiedAtUtc != null).OrderByDescending(a => a.ModifiedAtUtc).Take(8).Select(AssetProjections.ListItem).ToListAsync(ct);
        data.CriticalAssets = await active.Where(a => a.Criticality == Criticality.Critical)
            .OrderByDescending(a => a.Status != AssetStatus.Active).ThenBy(a => a.Name).Take(8).Select(AssetProjections.ListItem).ToListAsync(ct);

        if (org || teamId != null)
        {
            AssetProjections.Mask(data.RecentlyAdded, scope, hidden);
            AssetProjections.Mask(data.RecentlyUpdated, scope, hidden);
            AssetProjections.Mask(data.CriticalAssets, scope, hidden);
        }
        return data;
    }
}

public sealed class ReportService : IReportService
{
    private readonly AppDbContext _db;
    private readonly IAccessService _access;

    public ReportService(AppDbContext db, IAccessService access) { _db = db; _access = access; }

    public static readonly (string Key, string Title, string Description)[] Catalog =
    {
        ("inventory", "Asset inventory", "All active assets with identity, network and location details."),
        ("team-inventory", "Team inventory summary", "Asset counts per team and category, with operational status."),
        ("warranty", "Warranty expiration", "Assets whose warranty has expired or expires within the chosen window."),
        ("maintenance", "Maintenance", "Assets due for maintenance, in maintenance, or faulty."),
        ("missing-info", "Missing information", "Assets lacking owner, location, serial, vendor, model, IP or warranty data."),
        ("critical", "Critical assets", "All assets classified as Critical."),
        ("lifecycle", "Asset lifecycle", "Age, warranty state and decommission status for every asset."),
    };

    private sealed class Row
    {
        public string AssetId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Team { get; set; } = "";
        public string Category { get; set; } = "";
        public string Status { get; set; } = "";
        public string Criticality { get; set; } = "";
        public string Environment { get; set; } = "";
        public string? Vendor { get; set; }
        public string? Model { get; set; }
        public string? Serial { get; set; }
        public string? Ip { get; set; }
        public string? Mac { get; set; }
        public string? Hostname { get; set; }
        public string? Owner { get; set; }
        public string? Location { get; set; }
        public string? DataCenter { get; set; }
        public string? Rack { get; set; }
        public AssetStatus StatusEnum { get; set; }
        public Criticality CritEnum { get; set; }
        public DateOnly? Purchase { get; set; }
        public DateOnly? Warranty { get; set; }
        public DateOnly? LastMaint { get; set; }
        public DateOnly? NextMaint { get; set; }
        public DateTime? Decommissioned { get; set; }
    }

    public async Task<ReportResult> RunAsync(ReportParameters p, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        var info = Catalog.FirstOrDefault(c => c.Key == p.Type);
        if (info.Key == null) info = Catalog[0];
        var result = new ReportResult { Title = info.Title, Description = info.Description };

        IQueryable<Asset> q = _db.Assets.AsNoTracking();
        if (!scope.IsAdmin)
        {
            var ids = scope.TeamIds.ToArray();
            q = q.Where(a => ids.Contains(a.TeamId));
        }
        if (p.TeamId != null)
        {
            if (!scope.IsAdmin && !scope.IsMemberOf(p.TeamId.Value)) return result;
            var tid = p.TeamId.Value;
            q = q.Where(a => a.TeamId == tid);
        }
        var days = Math.Clamp(p.Days, 1, 3650);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (info.Key != "lifecycle") q = q.Where(a => a.Status != AssetStatus.Retired);

        var rows = await q.OrderBy(a => a.Team.Name).ThenBy(a => a.Name).Take(20000).Select(a => new Row
        {
            AssetId = a.AssetId, Name = a.Name, Team = a.Team.Name, Category = a.Category.Name,
            Vendor = a.Vendor != null ? a.Vendor.Name : null, Model = a.ModelNumber, Serial = a.SerialNumber,
            Ip = a.IPv4Address, Mac = a.MacAddress, Hostname = a.Hostname, Owner = a.OwnerName,
            Location = a.Location != null ? a.Location.Name : null, DataCenter = a.DataCenter != null ? a.DataCenter.Name : null,
            Rack = a.Rack != null ? a.Rack.Name : null, StatusEnum = a.Status, CritEnum = a.Criticality,
            Environment = a.Environment.ToString(), Purchase = a.PurchaseDate, Warranty = a.WarrantyExpiration,
            LastMaint = a.LastMaintenanceDate, NextMaint = a.NextMaintenanceDate, Decommissioned = a.DecommissionedAtUtc
        }).ToListAsync(ct);
        foreach (var r in rows) { r.Status = EnumText.Label(r.StatusEnum); r.Criticality = r.CritEnum.ToString(); }

        static string D(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "";
        static string S(string? s) => s ?? "";

        switch (info.Key)
        {
            case "team-inventory":
                result.Columns = new() { "Team", "Category", "Total", "Active", "In maintenance / Faulty", "In stock" };
                foreach (var g in rows.GroupBy(r => (r.Team, r.Category)).OrderBy(g => g.Key.Team).ThenBy(g => g.Key.Category))
                    result.Rows.Add(new() { g.Key.Team, g.Key.Category, g.Count().ToString(),
                        g.Count(r => r.StatusEnum == AssetStatus.Active).ToString(),
                        g.Count(r => r.StatusEnum == AssetStatus.InMaintenance || r.StatusEnum == AssetStatus.Faulty).ToString(),
                        g.Count(r => r.StatusEnum == AssetStatus.InStock).ToString() });
                break;
            case "warranty":
                result.Description += $" Window: next {days} days.";
                result.Columns = new() { "Asset ID", "Name", "Team", "Vendor", "Model", "Serial", "Warranty expires", "Days remaining", "State" };
                foreach (var r in rows.Where(r => r.Warranty != null && r.Warranty.Value <= today.AddDays(days)).OrderBy(r => r.Warranty))
                {
                    var left = r.Warranty!.Value.DayNumber - today.DayNumber;
                    result.Rows.Add(new() { r.AssetId, r.Name, r.Team, S(r.Vendor), S(r.Model), S(r.Serial), D(r.Warranty), left.ToString(), left < 0 ? "Expired" : "Expiring" });
                }
                break;
            case "maintenance":
                result.Description += $" Window: next {days} days.";
                result.Columns = new() { "Asset ID", "Name", "Team", "Status", "Last maintenance", "Next maintenance", "Overdue" };
                foreach (var r in rows.Where(r => (r.NextMaint != null && r.NextMaint.Value <= today.AddDays(days)) ||
                                                  r.StatusEnum == AssetStatus.InMaintenance || r.StatusEnum == AssetStatus.Faulty).OrderBy(r => r.NextMaint))
                    result.Rows.Add(new() { r.AssetId, r.Name, r.Team, r.Status, D(r.LastMaint), D(r.NextMaint), r.NextMaint != null && r.NextMaint < today ? "Yes" : "" });
                break;
            case "missing-info":
                result.Columns = new() { "Asset ID", "Name", "Team", "Category", "Missing fields" };
                foreach (var r in rows)
                {
                    var missing = new List<string>();
                    if (string.IsNullOrWhiteSpace(r.Owner)) missing.Add("Owner");
                    if (string.IsNullOrWhiteSpace(r.Location) && string.IsNullOrWhiteSpace(r.DataCenter)) missing.Add("Location");
                    if (string.IsNullOrWhiteSpace(r.Serial)) missing.Add("Serial number");
                    if (string.IsNullOrWhiteSpace(r.Vendor)) missing.Add("Vendor");
                    if (string.IsNullOrWhiteSpace(r.Model)) missing.Add("Model");
                    if (string.IsNullOrWhiteSpace(r.Ip)) missing.Add("IP address");
                    if (r.Warranty == null) missing.Add("Warranty");
                    if (missing.Count > 0) result.Rows.Add(new() { r.AssetId, r.Name, r.Team, r.Category, string.Join(", ", missing) });
                }
                break;
            case "critical":
                result.Columns = new() { "Asset ID", "Name", "Team", "Category", "Status", "Environment", "Owner", "Location", "Rack", "Warranty expires" };
                foreach (var r in rows.Where(r => r.CritEnum == Criticality.Critical))
                    result.Rows.Add(new() { r.AssetId, r.Name, r.Team, r.Category, r.Status, r.Environment, S(r.Owner), S(r.Location ?? r.DataCenter), S(r.Rack), D(r.Warranty) });
                break;
            case "lifecycle":
                result.Columns = new() { "Asset ID", "Name", "Team", "Category", "Status", "Purchase date", "Age (years)", "Warranty", "Warranty state", "Decommissioned" };
                foreach (var r in rows.OrderBy(r => r.Purchase))
                {
                    var age = r.Purchase == null ? "" : ((today.DayNumber - r.Purchase.Value.DayNumber) / 365.25).ToString("0.0");
                    var ws = r.Warranty == null ? "None" : (r.Warranty < today ? "Expired" : "Active");
                    result.Rows.Add(new() { r.AssetId, r.Name, r.Team, r.Category, r.Status, D(r.Purchase), age, D(r.Warranty), ws, r.Decommissioned?.ToString("yyyy-MM-dd") ?? "" });
                }
                break;
            default:
                result.Columns = new() { "Asset ID", "Name", "Team", "Category", "Vendor", "Model", "Serial", "Hostname", "IPv4", "MAC", "Location", "Data center", "Rack", "Status", "Criticality", "Environment" };
                foreach (var r in rows)
                    result.Rows.Add(new() { r.AssetId, r.Name, r.Team, r.Category, S(r.Vendor), S(r.Model), S(r.Serial), S(r.Hostname), S(r.Ip), S(r.Mac), S(r.Location), S(r.DataCenter), S(r.Rack), r.Status, r.Criticality, r.Environment });
                break;
        }
        return result;
    }

    public byte[] ToCsv(ReportResult report) => CsvHelper.Write(report.Columns, report.Rows);
}
