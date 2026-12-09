using System.Globalization;
using System.Linq.Expressions;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ITAM.Domain;

namespace ITAM.Infrastructure.Services;

public static class CsvHelper
{
    public static string Escape(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && (v[0] == '=' || v[0] == '+' || v[0] == '-' || v[0] == '@' || v[0] == '\t' || v[0] == '\r'))
            v = "'" + v; // neutralise spreadsheet formula injection
        if (v.Contains(',') || v.Contains('"') || v.Contains('\n') || v.Contains('\r'))
            v = "\"" + v.Replace("\"", "\"\"") + "\"";
        return v;
    }

    public static byte[] Write(IEnumerable<string> headers, IEnumerable<IEnumerable<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var r in rows) sb.AppendLine(string.Join(",", r.Select(Escape)));
        var preamble = new UTF8Encoding(true).GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        return preamble.Concat(body).ToArray();
    }

    public static List<List<string>> Parse(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        var i = 0;
        if (text.Length > 0 && text[0] == '\uFEFF') i = 1;
        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                    else inQuotes = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { row.Add(sb.ToString()); sb.Clear(); }
            else if (c == '\r') { }
            else if (c == '\n') { row.Add(sb.ToString()); sb.Clear(); rows.Add(row); row = new List<string>(); }
            else sb.Append(c);
        }
        if (sb.Length > 0 || row.Count > 0) { row.Add(sb.ToString()); rows.Add(row); }
        return rows.Where(r => r.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
    }
}

public static class AssetRules
{
    private static readonly Regex MacHex = new("^[0-9A-Fa-f]{12}$", RegexOptions.Compiled);

    public static HashSet<string> ParseRequired(string csv) =>
        new(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(f => AssetFieldCatalog.Optional.Contains(f)));

    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static string? NormalizeMac(string? mac)
    {
        var c = Clean(mac);
        if (c == null) return null;
        var hex = Regex.Replace(c, "[:\\-.\\s]", "");
        if (!MacHex.IsMatch(hex)) return c;
        return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2))).ToUpperInvariant();
    }

    public static void Normalize(AssetInput i)
    {
        i.Name = (i.Name ?? "").Trim();
        i.AssetTag = Clean(i.AssetTag);
        i.Hostname = Clean(i.Hostname);
        i.ModelNumber = Clean(i.ModelNumber);
        i.SerialNumber = Clean(i.SerialNumber);
        i.MacAddress = NormalizeMac(i.MacAddress);
        i.IPv4Address = Clean(i.IPv4Address);
        i.IPv6Address = Clean(i.IPv6Address);
        i.OwnerName = Clean(i.OwnerName);
        i.EmployeeId = Clean(i.EmployeeId);
        i.ResponsibleContact = Clean(i.ResponsibleContact);
        i.Floor = Clean(i.Floor);
        i.Room = Clean(i.Room);
        i.OsFirmwareVersion = Clean(i.OsFirmwareVersion);
        i.Supplier = Clean(i.Supplier);
        i.DocumentationUrl = Clean(i.DocumentationUrl);
        i.Notes = Clean(i.Notes);
        if (i.TypeId <= 0) i.TypeId = null;
        if (i.VendorId <= 0) i.VendorId = null;
        if (i.LocationId <= 0) i.LocationId = null;
        if (i.DataCenterId <= 0) i.DataCenterId = null;
        if (i.RackId <= 0) i.RackId = null;
    }

    /// <summary>Database-free validation: required fields (configurable) and formats.</summary>
    public static List<ValidationError> ValidateFormat(AssetInput i, IEnumerable<string> requiredFields)
    {
        var errors = new List<ValidationError>();
        foreach (var f in requiredFields)
        {
            var p = typeof(AssetInput).GetProperty(f);
            if (p == null) continue;
            var v = p.GetValue(i);
            if (v == null || (v is string s && string.IsNullOrWhiteSpace(s)))
                errors.Add(new ValidationError(f, $"{AssetFieldCatalog.Humanize(f)} is required."));
        }

        if (!string.IsNullOrWhiteSpace(i.IPv4Address))
        {
            var ok = IPAddress.TryParse(i.IPv4Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && i.IPv4Address.Count(c => c == '.') == 3;
            if (!ok) errors.Add(new ValidationError("IPv4Address", "IPv4 address is not valid (expected e.g. 10.20.30.40)."));
        }
        if (!string.IsNullOrWhiteSpace(i.IPv6Address))
        {
            var ok = IPAddress.TryParse(i.IPv6Address, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
            if (!ok) errors.Add(new ValidationError("IPv6Address", "IPv6 address is not valid."));
        }
        if (!string.IsNullOrWhiteSpace(i.MacAddress) && !Regex.IsMatch(i.MacAddress, "^([0-9A-F]{2}:){5}[0-9A-F]{2}$"))
            errors.Add(new ValidationError("MacAddress", "MAC address must contain 12 hexadecimal digits (e.g. AA:BB:CC:DD:EE:FF)."));
        if (!string.IsNullOrWhiteSpace(i.DocumentationUrl))
        {
            var ok = Uri.TryCreate(i.DocumentationUrl, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
            if (!ok) errors.Add(new ValidationError("DocumentationUrl", "Documentation URL must be a valid http(s) address."));
        }
        if (i.PurchaseDate != null && i.WarrantyExpiration != null && i.WarrantyExpiration < i.PurchaseDate)
            errors.Add(new ValidationError("WarrantyExpiration", "Warranty expiration cannot be earlier than the purchase date."));
        if (i.RackUnitPosition != null && i.RackUnitPosition < 1)
            errors.Add(new ValidationError("RackUnitPosition", "Rack unit position must be 1 or greater."));
        if (i.RackUnitSize != null && (i.RackUnitSize < 1 || i.RackUnitSize > 60))
            errors.Add(new ValidationError("RackUnitSize", "Rack unit size must be between 1 and 60."));
        return errors;
    }

    public static void Apply(Asset a, AssetInput i, int? rackDataCenterId)
    {
        a.Name = i.Name;
        a.AssetTag = i.AssetTag;
        a.Hostname = i.Hostname;
        a.CategoryId = i.CategoryId;
        a.TypeId = i.TypeId;
        a.VendorId = i.VendorId;
        a.ModelNumber = i.ModelNumber;
        a.SerialNumber = i.SerialNumber;
        a.MacAddress = i.MacAddress;
        a.IPv4Address = i.IPv4Address;
        a.IPv6Address = i.IPv6Address;
        a.OwnerName = i.OwnerName;
        a.EmployeeId = i.EmployeeId;
        a.TeamId = i.TeamId;
        a.ResponsibleContact = i.ResponsibleContact;
        a.LocationId = i.LocationId;
        a.Floor = i.Floor;
        a.Room = i.Room;
        a.RackId = i.RackId;
        a.DataCenterId = i.RackId != null ? (rackDataCenterId ?? i.DataCenterId) : i.DataCenterId;
        if (i.RackId != null)
        {
            a.RackUnitPosition = i.RackUnitPosition;
            a.RackUnitSize = i.RackUnitPosition != null ? (i.RackUnitSize ?? 1) : null;
        }
        else { a.RackUnitPosition = null; a.RackUnitSize = null; }
        a.Status = i.Status;
        a.Criticality = i.Criticality;
        a.Environment = i.Environment;
        a.OsFirmwareVersion = i.OsFirmwareVersion;
        a.PurchaseDate = i.PurchaseDate;
        a.WarrantyExpiration = i.WarrantyExpiration;
        a.Supplier = i.Supplier;
        a.DocumentationUrl = i.DocumentationUrl;
        a.Notes = i.Notes;
        a.LastMaintenanceDate = i.LastMaintenanceDate;
        a.NextMaintenanceDate = i.NextMaintenanceDate;
        if (a.Status == AssetStatus.Retired && a.DecommissionedAtUtc == null) a.DecommissionedAtUtc = DateTime.UtcNow;
        if (a.Status != AssetStatus.Retired) { a.DecommissionedAtUtc = null; }
    }
}

public static class AssetProjections
{
    public static readonly Expression<Func<Asset, AssetListItem>> ListItem = a => new AssetListItem
    {
        Id = a.Id,
        AssetId = a.AssetId,
        Name = a.Name,
        Hostname = a.Hostname,
        IPv4Address = a.IPv4Address,
        MacAddress = a.MacAddress,
        SerialNumber = a.SerialNumber,
        OwnerName = a.OwnerName,
        CategoryName = a.Category.Name,
        TypeName = a.Type != null ? a.Type.Name : null,
        VendorName = a.Vendor != null ? a.Vendor.Name : null,
        ModelNumber = a.ModelNumber,
        TeamId = a.TeamId,
        TeamName = a.Team.Name,
        TeamCode = a.Team.Code,
        LocationName = a.Location != null ? a.Location.Name : null,
        DataCenterName = a.DataCenter != null ? a.DataCenter.Name : null,
        RackName = a.Rack != null ? a.Rack.Name : null,
        Status = a.Status,
        Criticality = a.Criticality,
        Environment = a.Environment,
        WarrantyExpiration = a.WarrantyExpiration,
        CreatedAtUtc = a.CreatedAtUtc,
        ModifiedAtUtc = a.ModifiedAtUtc
    };

    /// <summary>Removes field values the viewer is not allowed to see (cross-team masking).</summary>
    public static void Mask(IEnumerable<AssetListItem> items, AccessScope scope, HashSet<string> hidden)
    {
        foreach (var it in items)
        {
            if (scope.SeesFullDetail(it.TeamId)) continue;
            it.IsMasked = true;
            if (hidden.Contains("Hostname")) it.Hostname = null;
            if (hidden.Contains("SerialNumber")) it.SerialNumber = null;
            if (hidden.Contains("MacAddress")) it.MacAddress = null;
            if (hidden.Contains("IPv4Address")) it.IPv4Address = null;
            if (hidden.Contains("OwnerName")) it.OwnerName = null;
            if (hidden.Contains("WarrantyExpiration")) it.WarrantyExpiration = null;
        }
    }
}
