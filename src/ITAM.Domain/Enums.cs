using System.ComponentModel.DataAnnotations;

namespace ITAM.Domain;

public enum AssetStatus { Active = 0, [Display(Name = "In Stock")] InStock = 1, [Display(Name = "In Maintenance")] InMaintenance = 2, Faulty = 3, Retired = 4 }
public enum Criticality { Low = 0, Medium = 1, High = 2, Critical = 3 }
public enum DeploymentEnvironment { Production = 0, Staging = 1, Development = 2, Testing = 3, DR = 4 }
public enum RelationshipType
{
    [Display(Name = "Connected to")] ConnectedTo = 0,
    [Display(Name = "Hosted on")] HostedOn = 1,
    [Display(Name = "Runs on")] RunsOn = 2,
    [Display(Name = "Depends on")] DependsOn = 3,
    [Display(Name = "Protected by")] ProtectedBy = 4,
    [Display(Name = "Managed by")] ManagedBy = 5,
    [Display(Name = "Powered by")] PoweredBy = 6,
    [Display(Name = "Backed up by")] BackedUpBy = 7
}
public enum CustomFieldType { Text = 0, Number = 1, Date = 2, Boolean = 3, Dropdown = 4 }
public enum NotificationType { Info = 0, Warranty = 1, Transfer = 2, Security = 3, Maintenance = 4 }

public static class EnumText
{
    public static string Label<T>(T value) where T : struct, Enum
    {
        var member = typeof(T).GetMember(value.ToString())[0];
        var attr = (DisplayAttribute?)Attribute.GetCustomAttribute(member, typeof(DisplayAttribute));
        return attr?.Name ?? value.ToString();
    }

    public static string Inverse(RelationshipType t) => t switch
    {
        RelationshipType.ConnectedTo => "Connected to",
        RelationshipType.HostedOn => "Hosts",
        RelationshipType.RunsOn => "Runs",
        RelationshipType.DependsOn => "Required by",
        RelationshipType.ProtectedBy => "Protects",
        RelationshipType.ManagedBy => "Manages",
        RelationshipType.PoweredBy => "Powers",
        RelationshipType.BackedUpBy => "Backs up",
        _ => t.ToString()
    };
}
