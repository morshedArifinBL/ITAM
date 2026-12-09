using System.ComponentModel.DataAnnotations;
using ITAM.Domain;

namespace ITAM.Infrastructure;

public record ValidationError(string Field, string Message);
public record CountItem(string Label, int Count);
public record AuditChange(string? Old, string? New);

public class ServiceResult
{
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
    public List<ValidationError> Errors { get; set; } = new();
    public static ServiceResult Ok() => new() { Succeeded = true };
    public static ServiceResult Fail(string error) => new() { Error = error };
    public static ServiceResult Fail(List<ValidationError> errors) => new() { Errors = errors, Error = errors.FirstOrDefault()?.Message };
}

public class ServiceResult<T> : ServiceResult
{
    public T? Value { get; set; }
    public static ServiceResult<T> Ok(T value) => new() { Succeeded = true, Value = value };
    public new static ServiceResult<T> Fail(string error) => new() { Error = error };
    public new static ServiceResult<T> Fail(List<ValidationError> errors) => new() { Errors = errors, Error = errors.FirstOrDefault()?.Message };
}

public class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

public class AssetSearchResult : PagedResult<AssetListItem>
{
    public HashSet<string> HiddenFields { get; set; } = new();
}

public class AssetSearchQuery
{
    public string? Q { get; set; }
    public int? TeamId { get; set; }
    public int? CategoryId { get; set; }
    public int? LocationId { get; set; }
    public int? DataCenterId { get; set; }
    public int? RackId { get; set; }
    public int? VendorId { get; set; }
    public AssetStatus? Status { get; set; }
    public Criticality? Criticality { get; set; }
    public DeploymentEnvironment? Environment { get; set; }
    public string? Ip { get; set; }
    public string? Mac { get; set; }
    public string? Hostname { get; set; }
    public string? Serial { get; set; }
    public string? Owner { get; set; }
    public bool MineOnly { get; set; }
    public bool IncludeRetired { get; set; }
    public string Sort { get; set; } = "name";
    public bool Desc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public class AssetListItem
{
    public int Id { get; set; }
    public string AssetId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Hostname { get; set; }
    public string? IPv4Address { get; set; }
    public string? MacAddress { get; set; }
    public string? SerialNumber { get; set; }
    public string? OwnerName { get; set; }
    public string CategoryName { get; set; } = "";
    public string? TypeName { get; set; }
    public string? VendorName { get; set; }
    public string? ModelNumber { get; set; }
    public int TeamId { get; set; }
    public string TeamName { get; set; } = "";
    public string TeamCode { get; set; } = "";
    public string? LocationName { get; set; }
    public string? DataCenterName { get; set; }
    public string? RackName { get; set; }
    public AssetStatus Status { get; set; }
    public Criticality Criticality { get; set; }
    public DeploymentEnvironment Environment { get; set; }
    public DateOnly? WarrantyExpiration { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ModifiedAtUtc { get; set; }
    public bool IsMasked { get; set; }
}

public class AssetInput
{
    public int? Id { get; set; }
    public string? ConcurrencyStamp { get; set; }

    [Required, StringLength(200), Display(Name = "Asset name")] public string Name { get; set; } = "";
    [StringLength(100), Display(Name = "Asset tag")] public string? AssetTag { get; set; }
    [StringLength(255)] public string? Hostname { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select a category."), Display(Name = "Category")] public int CategoryId { get; set; }
    [Display(Name = "Type")] public int? TypeId { get; set; }
    [Display(Name = "Vendor")] public int? VendorId { get; set; }
    [StringLength(100), Display(Name = "Model number")] public string? ModelNumber { get; set; }
    [StringLength(100), Display(Name = "Serial number")] public string? SerialNumber { get; set; }
    [StringLength(30), Display(Name = "MAC address")] public string? MacAddress { get; set; }
    [StringLength(15), Display(Name = "IPv4 address")] public string? IPv4Address { get; set; }
    [StringLength(45), Display(Name = "IPv6 address")] public string? IPv6Address { get; set; }
    [StringLength(150), Display(Name = "Owner name")] public string? OwnerName { get; set; }
    [StringLength(50), Display(Name = "Employee ID")] public string? EmployeeId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select the owning team."), Display(Name = "Owning team")] public int TeamId { get; set; }
    [StringLength(256), Display(Name = "Responsible contact")] public string? ResponsibleContact { get; set; }
    [Display(Name = "Location")] public int? LocationId { get; set; }
    [StringLength(30)] public string? Floor { get; set; }
    [StringLength(50)] public string? Room { get; set; }
    [Display(Name = "Data center")] public int? DataCenterId { get; set; }
    [Display(Name = "Rack")] public int? RackId { get; set; }
    [Display(Name = "Rack unit position")] public int? RackUnitPosition { get; set; }
    [Display(Name = "Rack units (size)")] public int? RackUnitSize { get; set; }
    public AssetStatus Status { get; set; } = AssetStatus.Active;
    public Criticality Criticality { get; set; } = Criticality.Medium;
    public DeploymentEnvironment Environment { get; set; } = DeploymentEnvironment.Production;
    [StringLength(100), Display(Name = "OS / firmware version")] public string? OsFirmwareVersion { get; set; }
    [Display(Name = "Purchase date")] public DateOnly? PurchaseDate { get; set; }
    [Display(Name = "Warranty expiration")] public DateOnly? WarrantyExpiration { get; set; }
    [StringLength(150)] public string? Supplier { get; set; }
    [StringLength(500), Display(Name = "Documentation URL")] public string? DocumentationUrl { get; set; }
    [StringLength(4000)] public string? Notes { get; set; }
    [Display(Name = "Last maintenance")] public DateOnly? LastMaintenanceDate { get; set; }
    [Display(Name = "Next maintenance")] public DateOnly? NextMaintenanceDate { get; set; }
    public Dictionary<int, string?> CustomFields { get; set; } = new();
}

/// <summary>Optional asset fields an administrator may mark as required, and fields whose cross-team visibility is configurable.</summary>
public static class AssetFieldCatalog
{
    public static readonly string[] Optional =
    {
        "AssetTag","Hostname","TypeId","VendorId","ModelNumber","SerialNumber","MacAddress","IPv4Address","IPv6Address",
        "OwnerName","EmployeeId","ResponsibleContact","LocationId","Floor","Room","DataCenterId","RackId",
        "OsFirmwareVersion","PurchaseDate","WarrantyExpiration","Supplier","DocumentationUrl","Notes"
    };

    public static readonly string[] Sensitive =
    {
        "Hostname","SerialNumber","MacAddress","IPv4Address","IPv6Address","OwnerName","EmployeeId",
        "ResponsibleContact","OsFirmwareVersion","PurchaseDate","WarrantyExpiration","Supplier","DocumentationUrl","Notes"
    };

    public static string Humanize(string name)
    {
        var src = name.EndsWith("Id") && name.Length > 2 ? name[..^2] : name;
        var sb = new System.Text.StringBuilder();
        foreach (var ch in src)
        {
            if (char.IsUpper(ch) && sb.Length > 0 && !char.IsUpper(sb[sb.Length - 1])) sb.Append(' ');
            sb.Append(ch);
        }
        return sb.ToString();
    }
}

public class AssetDetail
{
    public int Id { get; set; }
    public string AssetId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? AssetTag { get; set; }
    public string? Hostname { get; set; }
    public string CategoryName { get; set; } = "";
    public string? TypeName { get; set; }
    public string? VendorName { get; set; }
    public string? ModelNumber { get; set; }
    public string? SerialNumber { get; set; }
    public string? MacAddress { get; set; }
    public string? IPv4Address { get; set; }
    public string? IPv6Address { get; set; }
    public string? OwnerName { get; set; }
    public string? EmployeeId { get; set; }
    public int TeamId { get; set; }
    public string TeamName { get; set; } = "";
    public string TeamCode { get; set; } = "";
    public string? ResponsibleContact { get; set; }
    public string? LocationName { get; set; }
    public string? Building { get; set; }
    public string? Floor { get; set; }
    public string? Room { get; set; }
    public string? DataCenterName { get; set; }
    public int? RackId { get; set; }
    public string? RackName { get; set; }
    public int? RackUnitPosition { get; set; }
    public int? RackUnitSize { get; set; }
    public AssetStatus Status { get; set; }
    public Criticality Criticality { get; set; }
    public DeploymentEnvironment Environment { get; set; }
    public string? OsFirmwareVersion { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public DateOnly? WarrantyExpiration { get; set; }
    public string? Supplier { get; set; }
    public string? DocumentationUrl { get; set; }
    public string? Notes { get; set; }
    public DateOnly? LastMaintenanceDate { get; set; }
    public DateOnly? NextMaintenanceDate { get; set; }
    public DateTime? DecommissionedAtUtc { get; set; }
    public string? DecommissionReason { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedAtUtc { get; set; }

    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanTransfer { get; set; }
    public bool SeesFullDetail { get; set; }
    public HashSet<string> HiddenFields { get; set; } = new();
    public List<RelatedAssetItem> Relationships { get; set; } = new();
    public List<TransferItem> Transfers { get; set; } = new();
    public List<HistoryItem> History { get; set; } = new();
    public List<CustomFieldItem> CustomFields { get; set; } = new();
}

public class RelatedAssetItem
{
    public int RelationshipId { get; set; }
    public string Label { get; set; } = "";
    public int OtherId { get; set; }
    public string OtherAssetId { get; set; } = "";
    public string OtherName { get; set; } = "";
    public string OtherTeam { get; set; } = "";
    public string? Notes { get; set; }
    public bool CanOpen { get; set; }
    public bool CanRemove { get; set; }
}

public class TransferItem
{
    public DateTime TransferredAtUtc { get; set; }
    public string FromTeam { get; set; } = "";
    public string ToTeam { get; set; } = "";
    public string TransferredBy { get; set; } = "";
    public string ApprovedBy { get; set; } = "";
    public string? Notes { get; set; }
}

public class HistoryItem
{
    public DateTime TimestampUtc { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public List<ChangeLine> Changes { get; set; } = new();
}

public class ChangeLine
{
    public string Field { get; set; } = "";
    public string? Old { get; set; }
    public string? New { get; set; }
}

public class CustomFieldItem
{
    public string Label { get; set; } = "";
    public string? Value { get; set; }
}

public class TransferInput
{
    public int AssetId { get; set; }
    [Range(1, int.MaxValue, ErrorMessage = "Select the destination team."), Display(Name = "Destination team")] public int ToTeamId { get; set; }
    [Required, StringLength(256), Display(Name = "Approved by")] public string ApprovedBy { get; set; } = "";
    [StringLength(1000)] public string? Notes { get; set; }
}

public class AssetSuggestion
{
    public int Id { get; set; }
    public string AssetId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Team { get; set; } = "";
    public string? Ip { get; set; }
}

public class DashboardData
{
    public string ScopeLabel { get; set; } = "";
    public int TotalAssets { get; set; }
    public int TotalTeams { get; set; }
    public int TotalCategories { get; set; }
    public int CriticalCount { get; set; }
    public int WarrantyExpired { get; set; }
    public int Warranty30 { get; set; }
    public int Warranty60 { get; set; }
    public int Warranty90 { get; set; }
    public List<CountItem> ByTeam { get; set; } = new();
    public List<CountItem> ByCategory { get; set; } = new();
    public List<CountItem> ByLocation { get; set; } = new();
    public List<CountItem> ByStatus { get; set; } = new();
    public List<AssetListItem> RecentlyAdded { get; set; } = new();
    public List<AssetListItem> RecentlyUpdated { get; set; } = new();
    public List<AssetListItem> CriticalAssets { get; set; } = new();
}

public class ReportResult
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
}

public class ReportParameters
{
    public string Type { get; set; } = "inventory";
    public int? TeamId { get; set; }
    public int Days { get; set; } = 90;
}

public class RawImportRow
{
    public int RowNumber { get; set; }
    public Dictionary<string, string> Values { get; set; } = new();
}

public class StagedImport
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = "";
    public string FileName { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public int? DefaultTeamId { get; set; }
    public List<RawImportRow> Rows { get; set; } = new();
    public bool Committed { get; set; }
    public int ImportedCount { get; set; }
    public List<ImportRowResult> FinalResults { get; set; } = new();
}

public class ImportRowResult
{
    public int RowNumber { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Valid, Error, Duplicate or Imported</summary>
    public string Status { get; set; } = "Valid";
    public List<string> Messages { get; set; } = new();
    public Dictionary<string, string> Values { get; set; } = new();
}

public class ImportPreview
{
    public StagedImport Staged { get; set; } = new();
    public List<ImportRowResult> Rows { get; set; } = new();
    public int ValidCount => Rows.Count(r => r.Status == "Valid" || r.Status == "Imported");
    public int ErrorCount => Rows.Count(r => r.Status == "Error");
    public int DuplicateCount => Rows.Count(r => r.Status == "Duplicate");
}

public class FileResult2
{
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public string ContentType { get; set; } = "application/octet-stream";
    public string FileName { get; set; } = "file";
}
