using System.ComponentModel.DataAnnotations;

namespace ITAM.Domain;

public class AuditLog
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; }
    [MaxLength(450)] public string? UserId { get; set; }
    [MaxLength(256)] public string? UserName { get; set; }
    [Required, MaxLength(60)] public string Action { get; set; } = "";
    [Required, MaxLength(60)] public string EntityType { get; set; } = "";
    [MaxLength(100)] public string? EntityId { get; set; }
    [MaxLength(300)] public string? EntityLabel { get; set; }
    public string? Changes { get; set; }
    [MaxLength(64)] public string? IpAddress { get; set; }
}

public class Notification
{
    public int Id { get; set; }
    [Required, MaxLength(450)] public string UserId { get; set; } = "";
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(1000)] public string? Message { get; set; }
    [MaxLength(300)] public string? Link { get; set; }
    public NotificationType Type { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    [MaxLength(200)] public string? DedupKey { get; set; }
}

public class SystemSetting
{
    [Key, MaxLength(100)] public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>Controls whether a sensitive asset field is visible to users who are not on the owning team.</summary>
public class FieldVisibilityRule
{
    [Key, MaxLength(100)] public string FieldName { get; set; } = "";
    public bool VisibleToCrossTeam { get; set; } = true;
}
