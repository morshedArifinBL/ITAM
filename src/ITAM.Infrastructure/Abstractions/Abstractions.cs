using ITAM.Domain;

namespace ITAM.Infrastructure;

public interface ICurrentUserContext
{
    string? UserId { get; }
    string? UserName { get; }
    string? IpAddress { get; }
    bool IsAuthenticated { get; }
    IReadOnlyCollection<string> Roles { get; }
}

public sealed class AccessScope
{
    public AccessScope(string userId, string userName, HashSet<string> roles, HashSet<int> teamIds, bool allowGlobalDiscovery)
    {
        UserId = userId; UserName = userName; Roles = roles; TeamIds = teamIds; AllowGlobalDiscovery = allowGlobalDiscovery;
    }

    public string UserId { get; }
    public string UserName { get; }
    public HashSet<string> Roles { get; }
    public HashSet<int> TeamIds { get; }
    public bool AllowGlobalDiscovery { get; }

    public bool IsSuperAdmin => Roles.Contains(AppRoles.SuperAdmin);
    public bool IsOrgAdmin => Roles.Contains(AppRoles.OrgAdmin);
    public bool IsAdmin => IsSuperAdmin || IsOrgAdmin;
    public bool IsTeamAdmin => Roles.Contains(AppRoles.TeamAdmin);
    public bool IsTeamEditor => Roles.Contains(AppRoles.TeamEditor);
    public bool IsCrossTeamViewer => Roles.Contains(AppRoles.CrossTeamViewer);

    public bool CanViewAllTeams => IsAdmin || IsCrossTeamViewer || AllowGlobalDiscovery;
    public bool IsMemberOf(int teamId) => TeamIds.Contains(teamId);
    public bool CanView(int teamId) => CanViewAllTeams || IsMemberOf(teamId);
    /// <summary>True when the user may see unmasked field values for the team's assets.</summary>
    public bool SeesFullDetail(int teamId) => IsAdmin || IsMemberOf(teamId);
    public bool CanEdit(int teamId) => IsAdmin || ((IsTeamAdmin || IsTeamEditor) && IsMemberOf(teamId));
    public bool CanDelete(int teamId) => IsAdmin || (IsTeamAdmin && IsMemberOf(teamId));
    public bool CanTransfer(int fromTeamId) => CanDelete(fromTeamId);
    public bool CanManageTeam(int teamId) => IsAdmin || (IsTeamAdmin && IsMemberOf(teamId));
    public bool CanExportOrganization => IsAdmin;
    public bool CanExportTeam(int teamId) => IsAdmin || (IsMemberOf(teamId) && (IsTeamAdmin || IsTeamEditor || Roles.Contains(AppRoles.Viewer)));
    public bool CanEditAnyTeam => IsAdmin || ((IsTeamAdmin || IsTeamEditor) && TeamIds.Count > 0);
    public bool CanSeeAnyFullDetail => IsAdmin || TeamIds.Count > 0;
}

public interface IAccessService
{
    Task<AccessScope> GetScopeAsync(CancellationToken ct = default);
}

public interface ISettingsService
{
    Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken ct = default);
    Task<string> GetAsync(string key, string defaultValue = "", CancellationToken ct = default);
    Task<bool> GetBoolAsync(string key, bool defaultValue, CancellationToken ct = default);
    Task<int> GetIntAsync(string key, int defaultValue, CancellationToken ct = default);
    Task SetManyAsync(IDictionary<string, string> values, CancellationToken ct = default);
    Task<HashSet<string>> GetHiddenFieldsAsync(CancellationToken ct = default);
    Task SetFieldVisibilityAsync(IDictionary<string, bool> visibleToCrossTeam, CancellationToken ct = default);
}

public interface IAuditService
{
    Task LogAsync(string action, string entityType, string? entityId, string? label, object? changes = null,
        string? userId = null, string? userName = null, CancellationToken ct = default);
}

public interface INotificationService
{
    Task NotifyUsersAsync(IEnumerable<string> userIds, string title, string? message, string? link, NotificationType type, string? dedupKey = null, CancellationToken ct = default);
    Task NotifyTeamAsync(int teamId, string title, string? message, string? link, NotificationType type, string? dedupKey = null, CancellationToken ct = default);
    Task<int> RunWarrantyCheckAsync(CancellationToken ct = default);
}

public interface IAssetIdGenerator
{
    Task<string> NextAsync(CancellationToken ct = default);
}

public interface IAssetService
{
    Task<AssetSearchResult> SearchAsync(AssetSearchQuery query, CancellationToken ct = default);
    Task<List<AssetSuggestion>> SuggestAsync(string term, CancellationToken ct = default);
    Task<AssetDetail?> GetDetailAsync(int id, CancellationToken ct = default);
    Task<AssetInput?> GetInputForEditAsync(int id, CancellationToken ct = default);
    Task<HashSet<string>> GetRequiredFieldsAsync(CancellationToken ct = default);
    Task<List<ValidationError>> ValidateAsync(AssetInput input, int? existingId, AccessScope scope, CancellationToken ct = default);
    Task<ServiceResult<Asset>> CreateAsync(AssetInput input, CancellationToken ct = default);
    Task<ServiceResult> UpdateAsync(int id, AssetInput input, CancellationToken ct = default);
    Task<ServiceResult> DecommissionAsync(int id, string reason, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(int id, CancellationToken ct = default);
    Task<ServiceResult> TransferAsync(TransferInput input, CancellationToken ct = default);
    Task<ServiceResult> AddRelationshipAsync(int sourceId, string targetAssetId, RelationshipType type, string? notes, CancellationToken ct = default);
    Task<ServiceResult> RemoveRelationshipAsync(int relationshipId, CancellationToken ct = default);
}

public interface IDashboardService
{
    Task<DashboardData> GetAsync(int? teamId = null, CancellationToken ct = default);
}

public interface IReportService
{
    Task<ReportResult> RunAsync(ReportParameters p, CancellationToken ct = default);
    byte[] ToCsv(ReportResult report);
}

public interface IImportExportService
{
    Task<ServiceResult<Guid>> StageAsync(Stream file, string fileName, long length, int? defaultTeamId, CancellationToken ct = default);
    Task<ImportPreview?> PreviewAsync(Guid id, CancellationToken ct = default);
    Task<ImportPreview?> CommitAsync(Guid id, CancellationToken ct = default);
    Task<FileResult2> TemplateAsync(string format, CancellationToken ct = default);
    Task<ServiceResult<FileResult2>> ExportAsync(string format, int? teamId, CancellationToken ct = default);
    byte[] ErrorReportCsv(ImportPreview preview);
}

public interface IAppEmailSender
{
    bool IsConfigured { get; }
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default);
}
