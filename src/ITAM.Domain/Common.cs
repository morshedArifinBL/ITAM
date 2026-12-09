using System.ComponentModel.DataAnnotations;

namespace ITAM.Domain;

public abstract class BaseEntity
{
    public int Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    [MaxLength(256)] public string? CreatedBy { get; set; }
    public DateTime? ModifiedAtUtc { get; set; }
    [MaxLength(256)] public string? ModifiedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    [ConcurrencyCheck, MaxLength(32)] public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString("N");
}

/// <summary>Entities that are automatically written to the audit log on create/update/delete.</summary>
public interface IAuditedEntity
{
    string AuditLabel { get; }
}

public static class AppRoles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string OrgAdmin = "OrganizationAdmin";
    public const string TeamAdmin = "TeamAdmin";
    public const string TeamEditor = "TeamEditor";
    public const string Viewer = "Viewer";
    public const string CrossTeamViewer = "CrossTeamViewer";

    public const string Admins = SuperAdmin + "," + OrgAdmin;
    public const string AssetEditors = SuperAdmin + "," + OrgAdmin + "," + TeamAdmin + "," + TeamEditor;
    public const string TeamManagers = SuperAdmin + "," + OrgAdmin + "," + TeamAdmin;

    public static readonly string[] All = { SuperAdmin, OrgAdmin, TeamAdmin, TeamEditor, Viewer, CrossTeamViewer };

    public static string Display(string role) => role switch
    {
        SuperAdmin => "Super Admin",
        OrgAdmin => "Organization Admin",
        TeamAdmin => "Team Admin",
        TeamEditor => "Team Editor",
        Viewer => "Viewer",
        CrossTeamViewer => "Cross-Team Viewer",
        _ => role
    };
}

public static class SettingKeys
{
    public const string OrganizationName = "OrganizationName";
    public const string OrganizationShortName = "OrganizationShortName";
    public const string Tagline = "Tagline";
    public const string AssetIdPrefix = "AssetIdPrefix";
    public const string AssetIdPadding = "AssetIdPadding";
    public const string RequiredFields = "RequiredFields";
    public const string WarrantyAlertDays = "WarrantyAlertDays";
    public const string NotificationsEnabled = "NotificationsEnabled";
    public const string AllowGlobalDiscovery = "AllowGlobalDiscovery";
    public const string LogoBase64 = "LogoBase64";
    public const string LogoContentType = "LogoContentType";

    public static readonly Dictionary<string, string> Defaults = new()
    {
        [OrganizationName] = "Contoso Technology",
        [OrganizationShortName] = "Contoso",
        [Tagline] = "IT Asset & Infrastructure Registry",
        [AssetIdPrefix] = "AST-",
        [AssetIdPadding] = "6",
        [RequiredFields] = "",
        [WarrantyAlertDays] = "60",
        [NotificationsEnabled] = "true",
        [AllowGlobalDiscovery] = "false",
    };
}
