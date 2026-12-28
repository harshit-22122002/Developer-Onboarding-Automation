namespace DeveloperOnboarding.Api.Entities;

/// <summary>A permanent record of who changed or viewed managed data. Secret values are never stored here.</summary>
public class AuditEntry
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";
    public const string Viewed = "Viewed";

    public long AuditEntryId { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public int? ActorUserId { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;

    /// <summary>JSON list of changed fields.</summary>
    public string Changes { get; set; } = "[]";
    public string? IpAddress { get; set; }
}
