using System.ComponentModel.DataAnnotations;

namespace ITAM.Domain;

public class Asset : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(30)] public string AssetId { get; set; } = "";
    [Required, MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(100)] public string? AssetTag { get; set; }
    [MaxLength(255)] public string? Hostname { get; set; }

    public int CategoryId { get; set; }
    public AssetCategory Category { get; set; } = null!;
    public int? TypeId { get; set; }
    public AssetType? Type { get; set; }
    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }
    [MaxLength(100)] public string? ModelNumber { get; set; }
    [MaxLength(100)] public string? SerialNumber { get; set; }

    [MaxLength(17)] public string? MacAddress { get; set; }
    [MaxLength(15)] public string? IPv4Address { get; set; }
    [MaxLength(45)] public string? IPv6Address { get; set; }

    [MaxLength(150)] public string? OwnerName { get; set; }
    [MaxLength(50)] public string? EmployeeId { get; set; }
    public int TeamId { get; set; }
    public Team Team { get; set; } = null!;
    [MaxLength(256)] public string? ResponsibleContact { get; set; }

    public int? LocationId { get; set; }
    public Location? Location { get; set; }
    [MaxLength(30)] public string? Floor { get; set; }
    [MaxLength(50)] public string? Room { get; set; }
    public int? DataCenterId { get; set; }
    public DataCenter? DataCenter { get; set; }
    public int? RackId { get; set; }
    public Rack? Rack { get; set; }
    public int? RackUnitPosition { get; set; }
    public int? RackUnitSize { get; set; }

    public AssetStatus Status { get; set; } = AssetStatus.Active;
    public Criticality Criticality { get; set; } = Criticality.Medium;
    public DeploymentEnvironment Environment { get; set; } = DeploymentEnvironment.Production;
    [MaxLength(100)] public string? OsFirmwareVersion { get; set; }

    public DateOnly? PurchaseDate { get; set; }
    public DateOnly? WarrantyExpiration { get; set; }
    [MaxLength(150)] public string? Supplier { get; set; }
    [MaxLength(500)] public string? DocumentationUrl { get; set; }
    [MaxLength(4000)] public string? Notes { get; set; }
    public DateOnly? LastMaintenanceDate { get; set; }
    public DateOnly? NextMaintenanceDate { get; set; }

    public DateTime? DecommissionedAtUtc { get; set; }
    [MaxLength(500)] public string? DecommissionReason { get; set; }

    public ICollection<CustomFieldValue> CustomFieldValues { get; set; } = new List<CustomFieldValue>();
    public string AuditLabel => $"{AssetId} {Name}";
}

public class AssetRelationship : BaseEntity, IAuditedEntity
{
    public int SourceAssetId { get; set; }
    public Asset SourceAsset { get; set; } = null!;
    public int TargetAssetId { get; set; }
    public Asset TargetAsset { get; set; } = null!;
    public RelationshipType Type { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }
    public string AuditLabel => $"Relationship {SourceAssetId} -> {TargetAssetId} ({Type})";
}

public class AssetTransfer : BaseEntity
{
    public int AssetId { get; set; }
    public Asset Asset { get; set; } = null!;
    public int FromTeamId { get; set; }
    public Team FromTeam { get; set; } = null!;
    public int ToTeamId { get; set; }
    public Team ToTeam { get; set; } = null!;
    [MaxLength(450)] public string? TransferredByUserId { get; set; }
    [MaxLength(256)] public string TransferredByName { get; set; } = "";
    [MaxLength(256)] public string ApprovedByName { get; set; } = "";
    [MaxLength(1000)] public string? Notes { get; set; }
    public DateTime TransferredAtUtc { get; set; }
}

public class CustomFieldDefinition : BaseEntity, IAuditedEntity
{
    [Required, MaxLength(150)] public string Label { get; set; } = "";
    public CustomFieldType FieldType { get; set; }
    [MaxLength(1000)] public string? Options { get; set; }
    public bool IsRequired { get; set; }
    public int? CategoryId { get; set; }
    public AssetCategory? Category { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public string AuditLabel => $"Custom field {Label}";
}

public class CustomFieldValue
{
    public int Id { get; set; }
    public int AssetId { get; set; }
    public Asset Asset { get; set; } = null!;
    public int DefinitionId { get; set; }
    public CustomFieldDefinition Definition { get; set; } = null!;
    [MaxLength(2000)] public string? Value { get; set; }
}
