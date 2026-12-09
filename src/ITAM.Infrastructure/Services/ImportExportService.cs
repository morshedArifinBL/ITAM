using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ITAM.Domain;
using ITAM.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ITAM.Infrastructure.Services;

public sealed class ImportExportService : IImportExportService
{
    public static readonly string[] Columns =
    {
        "Name","AssetTag","Hostname","Category","Type","Vendor","Model","SerialNumber","MacAddress","IPv4Address","IPv6Address",
        "OwnerName","EmployeeId","TeamCode","ResponsibleContact","Location","Building","Floor","Room","DataCenter","Rack",
        "RackUnitPosition","RackUnitSize","Status","Criticality","Environment","OsFirmwareVersion","PurchaseDate",
        "WarrantyExpiration","Supplier","DocumentationUrl","Notes","LastMaintenanceDate","NextMaintenanceDate"
    };

    private const long MaxBytes = 5 * 1024 * 1024;
    private const int MaxRows = 5000;

    private readonly AppDbContext _db;
    private readonly IAccessService _access;
    private readonly ISettingsService _settings;
    private readonly IAssetIdGenerator _ids;
    private readonly IAuditService _audit;
    private readonly ICurrentUserContext _user;
    private readonly string _stagingDir;

    public ImportExportService(AppDbContext db, IAccessService access, ISettingsService settings, IAssetIdGenerator ids,
        IAuditService audit, ICurrentUserContext user, IConfiguration cfg)
    {
        _db = db; _access = access; _settings = settings; _ids = ids; _audit = audit; _user = user;
        _stagingDir = cfg["Import:StagingPath"] is { Length: > 0 } p ? p : Path.Combine(Path.GetTempPath(), "itam-imports");
    }

    // ------------------------------------------------------------ staging

    public async Task<ServiceResult<Guid>> StageAsync(Stream file, string fileName, long length, int? defaultTeamId, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        if (!scope.CanEditAnyTeam) return ServiceResult<Guid>.Fail("You do not have permission to import assets.");
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext != ".csv" && ext != ".xlsx") return ServiceResult<Guid>.Fail("Only .csv and .xlsx files are accepted.");
        if (length <= 0) return ServiceResult<Guid>.Fail("The file is empty.");
        if (length > MaxBytes) return ServiceResult<Guid>.Fail("The file is larger than 5 MB.");

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        if (ms.Length > MaxBytes) return ServiceResult<Guid>.Fail("The file is larger than 5 MB.");
        var bytes = ms.ToArray();

        List<List<string>> table;
        try
        {
            if (ext == ".xlsx")
            {
                if (bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4B) return ServiceResult<Guid>.Fail("The file is not a valid Excel workbook.");
                table = ReadXlsx(bytes);
            }
            else
            {
                if (Array.IndexOf(bytes, (byte)0) >= 0) return ServiceResult<Guid>.Fail("The file does not look like a CSV text file.");
                table = CsvHelper.Parse(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (Exception)
        {
            return ServiceResult<Guid>.Fail("The file could not be read. Check that it is a valid CSV/XLSX file.");
        }

        if (table.Count < 2) return ServiceResult<Guid>.Fail("The file has no data rows.");
        if (table.Count - 1 > MaxRows) return ServiceResult<Guid>.Fail($"A single import is limited to {MaxRows} rows.");

        var headers = table[0].Select(h => h.Trim()).ToList();
        var unknown = headers.Where(h => h.Length > 0 && !Columns.Contains(h, StringComparer.OrdinalIgnoreCase)).ToList();
        if (unknown.Count > 0) return ServiceResult<Guid>.Fail("Unknown column(s): " + string.Join(", ", unknown) + ". Download the template for the expected columns.");
        if (!headers.Contains("Name", StringComparer.OrdinalIgnoreCase)) return ServiceResult<Guid>.Fail("The 'Name' column is required.");

        var staged = new StagedImport { Id = Guid.NewGuid(), UserId = _user.UserId ?? "", FileName = Path.GetFileName(fileName), CreatedUtc = DateTime.UtcNow, DefaultTeamId = defaultTeamId };
        for (var r = 1; r < table.Count; r++)
        {
            var raw = new RawImportRow { RowNumber = r + 1 };
            for (var c = 0; c < headers.Count && c < table[r].Count; c++)
            {
                var canon = Columns.FirstOrDefault(x => x.Equals(headers[c], StringComparison.OrdinalIgnoreCase));
                if (canon != null) raw.Values[canon] = table[r][c] ?? "";
            }
            staged.Rows.Add(raw);
        }
        Directory.CreateDirectory(_stagingDir);
        CleanupOld();
        await File.WriteAllTextAsync(PathFor(staged.Id), JsonSerializer.Serialize(staged), ct);
        return ServiceResult<Guid>.Ok(staged.Id);
    }

    private static List<List<string>> ReadXlsx(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheets.First();
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        var table = new List<List<string>>();
        for (var r = 1; r <= lastRow; r++)
        {
            var row = new List<string>();
            for (var c = 1; c <= lastCol; c++)
            {
                var cell = ws.Cell(r, c);
                if (cell.IsEmpty()) row.Add("");
                else if (cell.DataType == XLDataType.DateTime) row.Add(cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                else row.Add(cell.GetFormattedString());
            }
            if (row.Any(x => !string.IsNullOrWhiteSpace(x))) table.Add(row);
        }
        return table;
    }

    private string PathFor(Guid id) => Path.Combine(_stagingDir, id.ToString("N") + ".json");

    private void CleanupOld()
    {
        try
        {
            foreach (var f in Directory.GetFiles(_stagingDir, "*.json"))
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2)) File.Delete(f);
        }
        catch (IOException) { }
    }

    private async Task<StagedImport?> LoadAsync(Guid id, CancellationToken ct)
    {
        var path = PathFor(id);
        if (!File.Exists(path)) return null;
        var staged = JsonSerializer.Deserialize<StagedImport>(await File.ReadAllTextAsync(path, ct));
        if (staged == null || staged.UserId != (_user.UserId ?? "")) return null; // only the uploader may see it
        return staged;
    }

    // ------------------------------------------------------------ validation

    private sealed class RowPlan
    {
        public ImportRowResult Result = new();
        public AssetInput? Input;
        public int? RackDcId;
    }

    private async Task<List<RowPlan>> PlanAsync(StagedImport staged, CancellationToken ct)
    {
        var scope = await _access.GetScopeAsync(ct);
        var requiredFields = AssetRules.ParseRequired(await _settings.GetAsync(SettingKeys.RequiredFields, "", ct));

        var cats = await _db.AssetCategories.AsNoTracking().ToListAsync(ct);
        var types = await _db.AssetTypes.AsNoTracking().ToListAsync(ct);
        var vendors = await _db.Vendors.AsNoTracking().ToListAsync(ct);
        var locs = await _db.Locations.AsNoTracking().ToListAsync(ct);
        var dcs = await _db.DataCenters.AsNoTracking().ToListAsync(ct);
        var racks = await _db.Racks.AsNoTracking().ToListAsync(ct);
        var teams = await _db.Teams.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);

        var existing = await _db.Assets.AsNoTracking()
            .Select(a => new { a.AssetTag, a.SerialNumber, a.Hostname, a.TeamId, a.RackId, a.RackUnitPosition, a.RackUnitSize, a.Status }).ToListAsync(ct);
        var tags = new HashSet<string>(existing.Where(e => e.AssetTag != null).Select(e => e.AssetTag!.ToLowerInvariant()));
        var serials = new HashSet<string>(existing.Where(e => e.SerialNumber != null).Select(e => e.SerialNumber!.ToLowerInvariant()));
        var hosts = new HashSet<string>(existing.Where(e => e.Hostname != null).Select(e => e.TeamId + "|" + e.Hostname!.ToLowerInvariant()));
        var occupancy = new Dictionary<int, List<(int s, int e)>>();
        foreach (var e in existing.Where(e => e.RackId != null && e.RackUnitPosition != null && e.Status != AssetStatus.Retired))
        {
            if (!occupancy.TryGetValue(e.RackId!.Value, out var l)) occupancy[e.RackId.Value] = l = new();
            l.Add((e.RackUnitPosition!.Value, e.RackUnitPosition.Value + (e.RackUnitSize ?? 1) - 1));
        }

        var plans = new List<RowPlan>();
        foreach (var raw in staged.Rows)
        {
            string V(string col) => raw.Values.TryGetValue(col, out var s) ? s.Trim() : "";
            var plan = new RowPlan();
            var res = plan.Result = new ImportRowResult { RowNumber = raw.RowNumber, Name = V("Name"), Values = raw.Values };
            var err = res.Messages;
            var inp = plan.Input = new AssetInput
            {
                Name = V("Name"), AssetTag = V("AssetTag"), Hostname = V("Hostname"), ModelNumber = V("Model"), SerialNumber = V("SerialNumber"),
                MacAddress = V("MacAddress"), IPv4Address = V("IPv4Address"), IPv6Address = V("IPv6Address"), OwnerName = V("OwnerName"),
                EmployeeId = V("EmployeeId"), ResponsibleContact = V("ResponsibleContact"), Floor = V("Floor"), Room = V("Room"),
                OsFirmwareVersion = V("OsFirmwareVersion"), Supplier = V("Supplier"), DocumentationUrl = V("DocumentationUrl"), Notes = V("Notes")
            };
            if (inp.Name.Length == 0) err.Add("Name is required.");
            if (inp.Name.Length > 200) err.Add("Name is longer than 200 characters.");

            // category / type
            var cat = cats.FirstOrDefault(c => c.Name.Equals(V("Category"), StringComparison.OrdinalIgnoreCase));
            if (V("Category").Length == 0) err.Add("Category is required.");
            else if (cat == null) err.Add($"Unknown category '{V("Category")}'.");
            else
            {
                inp.CategoryId = cat.Id;
                if (V("Type").Length > 0)
                {
                    var t = types.FirstOrDefault(x => x.CategoryId == cat.Id && x.Name.Equals(V("Type"), StringComparison.OrdinalIgnoreCase));
                    if (t == null) err.Add($"Unknown type '{V("Type")}' for category '{cat.Name}'.");
                    else inp.TypeId = t.Id;
                }
            }
            if (V("Vendor").Length > 0)
            {
                var v = vendors.FirstOrDefault(x => x.Name.Equals(V("Vendor"), StringComparison.OrdinalIgnoreCase));
                if (v == null) err.Add($"Unknown vendor '{V("Vendor")}'. Add it under Settings > Vendors first.");
                else inp.VendorId = v.Id;
            }

            // team
            Team? team = null;
            if (V("TeamCode").Length > 0) team = teams.FirstOrDefault(t => t.Code.Equals(V("TeamCode"), StringComparison.OrdinalIgnoreCase));
            else if (staged.DefaultTeamId != null) team = teams.FirstOrDefault(t => t.Id == staged.DefaultTeamId);
            else if (scope.TeamIds.Count == 1) team = teams.FirstOrDefault(t => t.Id == scope.TeamIds.First());
            if (team == null) err.Add(V("TeamCode").Length > 0 ? $"Unknown or inactive team code '{V("TeamCode")}'." : "TeamCode is required (or choose a default team).");
            else if (!scope.CanEdit(team.Id)) err.Add($"You are not allowed to import assets into team '{team.Code}'.");
            else inp.TeamId = team.Id;

            // location
            if (V("Location").Length > 0)
            {
                var l = locs.Where(x => x.Name.Equals(V("Location"), StringComparison.OrdinalIgnoreCase) &&
                                        (V("Building").Length == 0 || string.Equals(x.Building, V("Building"), StringComparison.OrdinalIgnoreCase))).ToList();
                if (l.Count == 0) err.Add($"Unknown location '{V("Location")}'.");
                else if (l.Count > 1) err.Add($"Location '{V("Location")}' is ambiguous; specify Building.");
                else inp.LocationId = l[0].Id;
            }
            // data center & rack
            DataCenter? dc = null;
            if (V("DataCenter").Length > 0)
            {
                dc = dcs.FirstOrDefault(x => x.Name.Equals(V("DataCenter"), StringComparison.OrdinalIgnoreCase));
                if (dc == null) err.Add($"Unknown data center '{V("DataCenter")}'.");
                else inp.DataCenterId = dc.Id;
            }
            Rack? rack = null;
            if (V("Rack").Length > 0)
            {
                var rs = racks.Where(x => x.Name.Equals(V("Rack"), StringComparison.OrdinalIgnoreCase) && (dc == null || x.DataCenterId == dc.Id)).ToList();
                if (rs.Count == 0) err.Add($"Unknown rack '{V("Rack")}'" + (dc != null ? $" in data center '{dc.Name}'." : "."));
                else if (rs.Count > 1) err.Add($"Rack '{V("Rack")}' exists in several data centers; specify DataCenter.");
                else { rack = rs[0]; inp.RackId = rack.Id; inp.DataCenterId = rack.DataCenterId; plan.RackDcId = rack.DataCenterId; }
            }
            if (V("RackUnitPosition").Length > 0) { if (int.TryParse(V("RackUnitPosition"), out var ru)) inp.RackUnitPosition = ru; else err.Add("RackUnitPosition must be a whole number."); }
            if (V("RackUnitSize").Length > 0) { if (int.TryParse(V("RackUnitSize"), out var rs2)) inp.RackUnitSize = rs2; else err.Add("RackUnitSize must be a whole number."); }

            // enums
            inp.Status = ParseEnum(V("Status"), AssetStatus.Active, "Status", err);
            inp.Criticality = ParseEnum(V("Criticality"), Criticality.Medium, "Criticality", err);
            inp.Environment = ParseEnum(V("Environment"), DeploymentEnvironment.Production, "Environment", err);

            // dates
            inp.PurchaseDate = ParseDate(V("PurchaseDate"), "PurchaseDate", err);
            inp.WarrantyExpiration = ParseDate(V("WarrantyExpiration"), "WarrantyExpiration", err);
            inp.LastMaintenanceDate = ParseDate(V("LastMaintenanceDate"), "LastMaintenanceDate", err);
            inp.NextMaintenanceDate = ParseDate(V("NextMaintenanceDate"), "NextMaintenanceDate", err);

            AssetRules.Normalize(inp);
            foreach (var e in AssetRules.ValidateFormat(inp, requiredFields)) err.Add(e.Message);
            // length checks for the remaining free-text columns
            foreach (var (prop, max) in new[] { ("AssetTag", 100), ("Hostname", 255), ("ModelNumber", 100), ("SerialNumber", 100), ("OwnerName", 150), ("EmployeeId", 50), ("ResponsibleContact", 256), ("Floor", 30), ("Room", 50), ("OsFirmwareVersion", 100), ("Supplier", 150), ("DocumentationUrl", 500), ("Notes", 4000) })
                if (((typeof(AssetInput).GetProperty(prop)!.GetValue(inp) as string)?.Length ?? 0) > max) err.Add($"{prop} is longer than {max} characters.");

            // rack overlap (including earlier rows of this same file)
            if (err.Count == 0 && rack != null && inp.RackUnitPosition != null && inp.Status != AssetStatus.Retired)
            {
                var s = inp.RackUnitPosition.Value; var e = s + (inp.RackUnitSize ?? 1) - 1;
                if (e > rack.TotalUnits) err.Add($"Rack units {s}-{e} exceed the rack capacity of {rack.TotalUnits}U.");
                else if (occupancy.TryGetValue(rack.Id, out var used) && used.Any(u => s <= u.e && e >= u.s)) err.Add($"Rack units {s}-{e} are already occupied in rack '{rack.Name}'.");
            }

            if (err.Count > 0) { res.Status = "Error"; plans.Add(plan); continue; }

            // duplicate detection - never overwrite
            var dup = new List<string>();
            if (inp.AssetTag != null && tags.Contains(inp.AssetTag.ToLowerInvariant())) dup.Add($"Asset tag '{inp.AssetTag}' already exists.");
            if (inp.SerialNumber != null && serials.Contains(inp.SerialNumber.ToLowerInvariant())) dup.Add($"Serial number '{inp.SerialNumber}' already exists.");
            if (inp.Hostname != null && hosts.Contains(inp.TeamId + "|" + inp.Hostname.ToLowerInvariant())) dup.Add($"Hostname '{inp.Hostname}' already exists in this team.");
            if (dup.Count > 0) { res.Status = "Duplicate"; res.Messages.AddRange(dup); plans.Add(plan); continue; }

            // reserve keys so later rows in the same file are flagged
            if (inp.AssetTag != null) tags.Add(inp.AssetTag.ToLowerInvariant());
            if (inp.SerialNumber != null) serials.Add(inp.SerialNumber.ToLowerInvariant());
            if (inp.Hostname != null) hosts.Add(inp.TeamId + "|" + inp.Hostname.ToLowerInvariant());
            if (rack != null && inp.RackUnitPosition != null && inp.Status != AssetStatus.Retired)
            {
                if (!occupancy.TryGetValue(rack.Id, out var l2)) occupancy[rack.Id] = l2 = new();
                l2.Add((inp.RackUnitPosition.Value, inp.RackUnitPosition.Value + (inp.RackUnitSize ?? 1) - 1));
            }
            res.Status = "Valid";
            plans.Add(plan);
        }
        return plans;
    }

    private static T ParseEnum<T>(string v, T def, string col, List<string> err) where T : struct, Enum
    {
        if (v.Length == 0) return def;
        var norm = v.Replace(" ", "").Replace("-", "").Replace("_", "");
        if (Enum.TryParse<T>(norm, true, out var r) && Enum.IsDefined(typeof(T), r)) return r;
        err.Add($"{col} '{v}' is not valid. Allowed: {string.Join(", ", Enum.GetNames<T>())}.");
        return def;
    }

    private static DateOnly? ParseDate(string v, string col, List<string> err)
    {
        if (v.Length == 0) return null;
        if (DateOnly.TryParseExact(v, new[] { "yyyy-MM-dd", "yyyy/MM/dd", "dd-MMM-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return DateOnly.FromDateTime(dt);
        err.Add($"{col} '{v}' is not a valid date (use yyyy-MM-dd).");
        return null;
    }

    public async Task<ImportPreview?> PreviewAsync(Guid id, CancellationToken ct = default)
    {
        var staged = await LoadAsync(id, ct);
        if (staged == null) return null;
        if (staged.Committed) return new ImportPreview { Staged = staged, Rows = staged.FinalResults };
        var plans = await PlanAsync(staged, ct);
        return new ImportPreview { Staged = staged, Rows = plans.Select(p => p.Result).ToList() };
    }

    public async Task<ImportPreview?> CommitAsync(Guid id, CancellationToken ct = default)
    {
        var staged = await LoadAsync(id, ct);
        if (staged == null) return null;
        if (staged.Committed) return new ImportPreview { Staged = staged, Rows = staged.FinalResults };
        var scope = await _access.GetScopeAsync(ct);
        if (!scope.CanEditAnyTeam) return null;

        var plans = await PlanAsync(staged, ct);
        var imported = 0;
        var batch = 0;
        foreach (var p in plans.Where(p => p.Result.Status == "Valid"))
        {
            var asset = new Asset { AssetId = await _ids.NextAsync(ct) };
            AssetRules.Apply(asset, p.Input!, p.RackDcId);
            _db.Assets.Add(asset);
            p.Result.Status = "Imported";
            p.Result.Messages.Add("Created as " + asset.AssetId);
            imported++;
            if (++batch >= 200) { await _db.SaveChangesAsync(ct); batch = 0; }
        }
        if (batch > 0) await _db.SaveChangesAsync(ct);

        staged.Committed = true;
        staged.ImportedCount = imported;
        staged.FinalResults = plans.Select(p => p.Result).ToList();
        await File.WriteAllTextAsync(PathFor(staged.Id), JsonSerializer.Serialize(staged), ct);
        await _audit.LogAsync("Import", nameof(Asset), null, $"{imported} assets imported from {staged.FileName}",
            new Dictionary<string, AuditChange>
            {
                ["Imported"] = new(null, imported.ToString()),
                ["Skipped (errors)"] = new(null, staged.FinalResults.Count(r => r.Status == "Error").ToString()),
                ["Skipped (duplicates)"] = new(null, staged.FinalResults.Count(r => r.Status == "Duplicate").ToString())
            }, ct: ct);
        return new ImportPreview { Staged = staged, Rows = staged.FinalResults };
    }

    public byte[] ErrorReportCsv(ImportPreview preview)
    {
        var headers = new List<string> { "RowNumber", "Status", "Messages" };
        headers.AddRange(Columns);
        var rows = preview.Rows.Where(r => r.Status == "Error" || r.Status == "Duplicate").Select(r =>
        {
            var cells = new List<string?> { r.RowNumber.ToString(), r.Status, string.Join(" | ", r.Messages) };
            cells.AddRange(Columns.Select(c => r.Values.TryGetValue(c, out var v) ? v : ""));
            return (IEnumerable<string?>)cells;
        });
        return CsvHelper.Write(headers, rows);
    }

    // ------------------------------------------------------------ templates & export

    public async Task<FileResult2> TemplateAsync(string format, CancellationToken ct = default)
    {
        var sample = new[] { "Core Switch 01","TAG-0001","sw-core-01","Switch","Core Switch","Cisco","C9500-48Y4C","FDO1234ABCD","AA:BB:CC:DD:EE:01","10.10.0.1","","Jane Doe","E1001","NETOPS","netops@example.test","HQ - Tower A","Tower A","3","3.14","Primary DC","R01","20","1","Active","High","Production","IOS-XE 17.9","2024-01-15","2027-01-15","Example Supplier","https://docs.example.test/sw-core-01","Sample row - delete before import","","" };
        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet("Assets");
            for (var c = 0; c < Columns.Length; c++) { ws.Cell(1, c + 1).Value = Columns[c]; ws.Cell(2, c + 1).Value = sample[c]; }
            ws.Row(1).Style.Font.Bold = true;
            ws.Columns().AdjustToContents();
            var lk = wb.AddWorksheet("Allowed values");
            var col = 1;
            void List(string title, IEnumerable<string> values)
            {
                lk.Cell(1, col).Value = title; lk.Cell(1, col).Style.Font.Bold = true;
                var r = 2; foreach (var v in values) lk.Cell(r++, col).Value = v;
                col++;
            }
            List("Status", Enum.GetNames<AssetStatus>());
            List("Criticality", Enum.GetNames<Criticality>());
            List("Environment", Enum.GetNames<DeploymentEnvironment>());
            List("Category", await _db.AssetCategories.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync(ct));
            List("Vendor", await _db.Vendors.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync(ct));
            List("TeamCode", await _db.Teams.AsNoTracking().OrderBy(c => c.Code).Select(c => c.Code).ToListAsync(ct));
            lk.Columns().AdjustToContents();
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return new FileResult2 { Data = ms.ToArray(), ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileName = "asset-import-template.xlsx" };
        }
        return new FileResult2 { Data = CsvHelper.Write(Columns, new[] { sample.AsEnumerable<string?>() }), ContentType = "text/csv", FileName = "asset-import-template.csv" };
    }

    public async Task<ServiceResult<FileResult2>> ExportAsync(string format, int? teamId, CancellationToken ct = default)
    {
        var scope = await _access.GetScopeAsync(ct);
        IQueryable<Asset> q = _db.Assets.AsNoTracking();
        string name;
        if (teamId == null)
        {
            if (!scope.CanExportOrganization) return ServiceResult<FileResult2>.Fail("You do not have permission to export the whole organization's inventory.");
            name = "assets-organization";
        }
        else
        {
            if (!scope.CanExportTeam(teamId.Value)) return ServiceResult<FileResult2>.Fail("You do not have permission to export this team's inventory.");
            var tid = teamId.Value;
            q = q.Where(a => a.TeamId == tid);
            name = "assets-" + (await _db.Teams.Where(t => t.Id == tid).Select(t => t.Code).FirstOrDefaultAsync(ct) ?? "team").ToLowerInvariant();
        }

        var data = await q.OrderBy(a => a.Team.Name).ThenBy(a => a.Name).Select(a => new
        {
            a.AssetId, a.Name, a.AssetTag, a.Hostname, Category = a.Category.Name, Type = a.Type != null ? a.Type.Name : null,
            Vendor = a.Vendor != null ? a.Vendor.Name : null, a.ModelNumber, a.SerialNumber, a.MacAddress, a.IPv4Address, a.IPv6Address,
            a.OwnerName, a.EmployeeId, TeamCode = a.Team.Code, a.ResponsibleContact,
            Location = a.Location != null ? a.Location.Name : null, Building = a.Location != null ? a.Location.Building : null,
            a.Floor, a.Room, DataCenter = a.DataCenter != null ? a.DataCenter.Name : null, Rack = a.Rack != null ? a.Rack.Name : null,
            a.RackUnitPosition, a.RackUnitSize, a.Status, a.Criticality, a.Environment, a.OsFirmwareVersion, a.PurchaseDate,
            a.WarrantyExpiration, a.Supplier, a.DocumentationUrl, a.Notes, a.LastMaintenanceDate, a.NextMaintenanceDate
        }).ToListAsync(ct);

        static string D(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "";
        var headers = new List<string> { "AssetId" };
        headers.AddRange(Columns);
        var rows = data.Select(a => new List<string?>
        {
            a.AssetId, a.Name, a.AssetTag, a.Hostname, a.Category, a.Type, a.Vendor, a.ModelNumber, a.SerialNumber, a.MacAddress, a.IPv4Address,
            a.IPv6Address, a.OwnerName, a.EmployeeId, a.TeamCode, a.ResponsibleContact, a.Location, a.Building, a.Floor, a.Room, a.DataCenter,
            a.Rack, a.RackUnitPosition?.ToString(), a.RackUnitSize?.ToString(), a.Status.ToString(), a.Criticality.ToString(), a.Environment.ToString(),
            a.OsFirmwareVersion, D(a.PurchaseDate), D(a.WarrantyExpiration), a.Supplier, a.DocumentationUrl, a.Notes, D(a.LastMaintenanceDate), D(a.NextMaintenanceDate)
        }).ToList();

        FileResult2 file;
        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet("Assets");
            for (var c = 0; c < headers.Count; c++) ws.Cell(1, c + 1).Value = headers[c];
            ws.Row(1).Style.Font.Bold = true;
            for (var r = 0; r < rows.Count; r++)
                for (var c = 0; c < rows[r].Count; c++)
                {
                    var v = rows[r][c] ?? "";
                    if (v.Length > 0 && "=+-@\t\r".IndexOf(v[0]) >= 0) v = "'" + v;
                    ws.Cell(r + 2, c + 1).Value = v;
                }
            ws.SheetView.FreezeRows(1);
            ws.Columns().Width = 18;
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            file = new FileResult2 { Data = ms.ToArray(), ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileName = name + ".xlsx" };
        }
        else file = new FileResult2 { Data = CsvHelper.Write(headers, rows), ContentType = "text/csv", FileName = name + ".csv" };

        await _audit.LogAsync("Export", nameof(Asset), null, $"{rows.Count} assets exported ({name})", ct: ct);
        return ServiceResult<FileResult2>.Ok(file);
    }
}
