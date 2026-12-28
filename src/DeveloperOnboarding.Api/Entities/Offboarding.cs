namespace DeveloperOnboarding.Api.Entities;

/// <summary>Cleanup that follows deactivating a developer who received project secrets.</summary>
public class Offboarding
{
    public int OffboardingId { get; set; }
    public int DeveloperId { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Names of the shared secrets that should be rotated, one project per line.</summary>
    public string SecretsToRotate { get; set; } = string.Empty;
    public DateTime? SecretsRotatedAt { get; set; }
    public string? SecretsRotatedBy { get; set; }
    public Developer Developer { get; set; } = null!;
    public ICollection<DeviceCleanup> Cleanups { get; set; } = new List<DeviceCleanup>();
}

/// <summary>Removal of the agent's .env values from one computer.</summary>
public class DeviceCleanup
{
    public const string Pending = "Pending";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Unreachable = "Unreachable";
    public const string Cancelled = "Cancelled";

    public int DeviceCleanupId { get; set; }
    public int OffboardingId { get; set; }
    public int DeviceId { get; set; }
    public string Status { get; set; } = Pending;

    /// <summary>Workspace folders holding a .env file, as JSON.</summary>
    public string Folders { get; set; } = "[]";
    public int RemovedVariables { get; set; }
    public string? Note { get; set; }
    public DateTime? FinishedAt { get; set; }
    public Offboarding Offboarding { get; set; } = null!;
    public Device Device { get; set; } = null!;

    public void Finish(string status, string? note = null)
    {
        Status = status;
        Note = note is { Length: > 400 } ? note[..400] : note;
        FinishedAt = DateTime.UtcNow;
    }
}
