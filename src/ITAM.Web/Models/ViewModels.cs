using System.ComponentModel.DataAnnotations;
using ITAM.Domain;
using ITAM.Infrastructure;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ITAM.Web.Models;

public class LoginVm
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
    [Display(Name = "Keep me signed in")] public bool RememberMe { get; set; }
}

public class ForgotPasswordVm { [Required, EmailAddress] public string Email { get; set; } = ""; }

public class ResetPasswordVm
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required] public string Token { get; set; } = "";
    [Required, DataType(DataType.Password), Display(Name = "New password")] public string NewPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match."), Display(Name = "Confirm password")] public string ConfirmPassword { get; set; } = "";
}

public class ProfileVm
{
    public string Email { get; set; } = "";
    public string RolesText { get; set; } = "";
    public string TeamsText { get; set; } = "";
    [Required, StringLength(150), Display(Name = "Full name")] public string FullName { get; set; } = "";
    [StringLength(50), Display(Name = "Employee ID")] public string? EmployeeId { get; set; }
    [StringLength(150)] public string? Department { get; set; }
    [Display(Name = "Theme")] public string Theme { get; set; } = "light";
    [Display(Name = "Warranty and maintenance alerts")] public bool NotifyWarranty { get; set; } = true;
    [Display(Name = "Ownership transfer alerts")] public bool NotifyTransfers { get; set; } = true;
}

public class ChangePasswordVm
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")] public string CurrentPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Display(Name = "New password")] public string NewPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match."), Display(Name = "Confirm new password")] public string ConfirmPassword { get; set; } = "";
}

public class SearchPageVm
{
    public AssetSearchQuery Query { get; set; } = new();
    public AssetSearchResult Result { get; set; } = new();
    public string FormAction { get; set; } = "Index";
    public string FormController { get; set; } = "Assets";
    public string Heading { get; set; } = "";
    public string Subheading { get; set; } = "";
    public List<SelectListItem> Teams { get; set; } = new();
    public List<SelectListItem> Categories { get; set; } = new();
    public List<SelectListItem> Locations { get; set; } = new();
    public List<SelectListItem> DataCenters { get; set; } = new();
    public List<SelectListItem> Vendors { get; set; } = new();
    public bool CanCreate { get; set; }
}

public class AssetFormVm
{
    public AssetInput Input { get; set; } = new();
    public bool IsEdit { get; set; }
    public string? TeamName { get; set; }
    public string? AssetIdText { get; set; }
    public HashSet<string> Required { get; set; } = new();
    public List<SelectListItem> Teams { get; set; } = new();
    public List<SelectListItem> Categories { get; set; } = new();
    public List<SelectListItem> Types { get; set; } = new();
    public List<SelectListItem> Vendors { get; set; } = new();
    public List<SelectListItem> Locations { get; set; } = new();
    public List<SelectListItem> DataCenters { get; set; } = new();
    public List<SelectListItem> Racks { get; set; } = new();
    public List<CustomFieldDefinition> CustomFieldDefs { get; set; } = new();
}

public class AssetDetailsVm
{
    public AssetDetail Asset { get; set; } = null!;
    public RelationshipForm Relationship { get; set; } = new();
}

public class RelationshipForm
{
    public string TargetAssetId { get; set; } = "";
    public RelationshipType Type { get; set; }
    public string? Notes { get; set; }
}

public class TransferVm
{
    public AssetDetail Asset { get; set; } = null!;
    public TransferInput Input { get; set; } = new();
    public List<SelectListItem> Teams { get; set; } = new();
}

public class TeamEditVm
{
    public int? Id { get; set; }
    [Required, StringLength(150)] public string Name { get; set; } = "";
    [Required, StringLength(20), RegularExpression("^[A-Za-z0-9_-]+$", ErrorMessage = "Use letters, digits, '-' or '_' only.")] public string Code { get; set; } = "";
    [StringLength(1000)] public string? Description { get; set; }
    [StringLength(150)] public string? Department { get; set; }
    [StringLength(150), Display(Name = "Team lead")] public string? LeadName { get; set; }
    [EmailAddress, StringLength(256)] public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
    public string? ConcurrencyStamp { get; set; }
}

public class TeamDetailsVm
{
    public Team Team { get; set; } = null!;
    public DashboardData Dashboard { get; set; } = new();
    public List<(string UserId, string Name, string Email, string Role, bool Active)> Members { get; set; } = new();
    public List<SelectListItem> AvailableUsers { get; set; } = new();
    public bool CanManage { get; set; }
}

public class UserListItem
{
    public string Id { get; set; } = "";
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Role { get; set; } = "";
    public string Teams { get; set; } = "";
    public bool IsActive { get; set; }
    public bool Locked { get; set; }
    public DateTime? LastLoginUtc { get; set; }
}

public class UserEditVm
{
    public string? Id { get; set; }
    [Required, EmailAddress, StringLength(256)] public string Email { get; set; } = "";
    [Required, StringLength(150), Display(Name = "Full name")] public string FullName { get; set; } = "";
    [StringLength(50), Display(Name = "Employee ID")] public string? EmployeeId { get; set; }
    [StringLength(150)] public string? Department { get; set; }
    [Required] public string Role { get; set; } = AppRoles.Viewer;
    public bool IsActive { get; set; } = true;
    [DataType(DataType.Password), Display(Name = "Initial password")] public string? Password { get; set; }
    public List<int> TeamIds { get; set; } = new();
    public List<SelectListItem> AllTeams { get; set; } = new();
    public List<SelectListItem> Roles { get; set; } = new();
}

public class ImportIndexVm
{
    public List<SelectListItem> Teams { get; set; } = new();
    public List<SelectListItem> ExportTeams { get; set; } = new();
    public bool CanImport { get; set; }
    public bool CanExportOrg { get; set; }
}

public class SettingsVm
{
    [Required, StringLength(150), Display(Name = "Organization name")] public string OrganizationName { get; set; } = "";
    [StringLength(40), Display(Name = "Short name")] public string OrganizationShortName { get; set; } = "";
    [StringLength(150)] public string Tagline { get; set; } = "";
    [StringLength(20), Display(Name = "Asset ID prefix")] public string AssetIdPrefix { get; set; } = "AST-";
    [Range(1, 12), Display(Name = "Asset ID digits")] public int AssetIdPadding { get; set; } = 6;
    [Range(1, 730), Display(Name = "Warranty alert window (days)")] public int WarrantyAlertDays { get; set; } = 60;
    [Display(Name = "Enable in-app notifications")] public bool NotificationsEnabled { get; set; } = true;
    [Display(Name = "Let every signed-in user search across all teams (masked fields still apply)")] public bool AllowGlobalDiscovery { get; set; }
    public List<string> RequiredFields { get; set; } = new();
    public bool HasLogo { get; set; }
}
