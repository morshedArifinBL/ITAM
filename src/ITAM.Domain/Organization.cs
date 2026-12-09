using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace ITAM.Domain;

public class ApplicationUser : IdentityUser
{
    [MaxLength(150)] public string FullName { get; set; } = "";
    [MaxLength(50)] public string? EmployeeId { get; set; }
    [MaxLength(150)] public string? Department { get; set; }
    public bool IsActive { get; set; } = true;
    [MaxLength(20)] public string ThemePreference { get; set; } = "light";
    public bool NotifyWarranty { get; set; } = true;
    public bool NotifyTransfers { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginUtc { get; set; }
    public ICollection<UserTeam> Teams { get; set; } = new List<UserTeam>();
}

public class Team : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [Required, MaxLength(20)] public string Code { get; set; } = "";
    [MaxLength(1000)] public string? Description { get; set; }
    [MaxLength(150)] public string? Department { get; set; }
    [MaxLength(150)] public string? LeadName { get; set; }
    [MaxLength(256)] public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<UserTeam> Members { get; set; } = new List<UserTeam>();
    public ICollection<Asset> Assets { get; set; } = new List<Asset>();
    public string AuditLabel => $"{Code} - {Name}";
}

public class UserTeam : IAuditedEntity
{
    [Required] public string UserId { get; set; } = "";
    public ApplicationUser User { get; set; } = null!;
    public int TeamId { get; set; }
    public Team Team { get; set; } = null!;
    public DateTime AddedAtUtc { get; set; } = DateTime.UtcNow;
    public string AuditLabel => $"Membership user={UserId} team={TeamId}";
}

public class AssetCategory : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public ICollection<AssetType> Types { get; set; } = new List<AssetType>();
    public string AuditLabel => $"Category {Name}";
}

public class AssetType : BaseEntity, IAuditedEntity
{
    public int CategoryId { get; set; }
    public AssetCategory Category { get; set; } = null!;
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    public string AuditLabel => $"Type {Name}";
}

public class Vendor : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [MaxLength(300)] public string? Website { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }
    public string AuditLabel => $"Vendor {Name}";
}

/// <summary>A reusable site/building record (office location).</summary>
public class Location : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [MaxLength(100)] public string? Building { get; set; }
    [MaxLength(300)] public string? Address { get; set; }
    [MaxLength(100)] public string? City { get; set; }
    [MaxLength(100)] public string? Country { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }
    public string AuditLabel => $"Location {Name}" + (string.IsNullOrEmpty(Building) ? "" : $" / {Building}");
}

public class DataCenter : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(150)] public string Name { get; set; } = "";
    [MaxLength(20)] public string? Code { get; set; }
    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [MaxLength(300)] public string? Address { get; set; }
    [MaxLength(20)] public string? Tier { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }
    public ICollection<Rack> Racks { get; set; } = new List<Rack>();
    public string AuditLabel => $"Data center {Name}";
}

public class Rack : BaseEntity, IAuditedEntity
{
    public int DataCenterId { get; set; }
    public DataCenter DataCenter { get; set; } = null!;
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(30)] public string? RackNumber { get; set; }
    [MaxLength(50)] public string? Row { get; set; }
    public int TotalUnits { get; set; } = 42;
    [MaxLength(500)] public string? Notes { get; set; }
    public ICollection<Asset> Assets { get; set; } = new List<Asset>();
    public string AuditLabel => $"Rack {Name}";
}
