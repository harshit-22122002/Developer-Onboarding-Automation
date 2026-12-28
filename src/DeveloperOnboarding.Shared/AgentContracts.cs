using System.ComponentModel.DataAnnotations;

namespace DeveloperOnboarding.Shared;

/// <summary>Headers carrying the device-specific credential issued at registration.</summary>
public static class DeviceHeaders
{
    public const string DeviceId = "X-Device-Id";
    public const string DeviceKey = "X-Device-Key";
}

public record RegisterDeviceRequest(
    [Required, StringLength(20)] string PairingCode,
    [Required, StringLength(100)] string MachineName,
    [Required, StringLength(200)] string OperatingSystem,
    [StringLength(30)] string? AgentVersion,
    bool ReplaceExisting = false);

public record RegisterDeviceResponse(int DeviceId, string DeviceKey);

public record HeartbeatRequest([StringLength(30)] string? AgentVersion);

public record HeartbeatResponse(bool ScanRequested);

public record ScannedSoftware(
    [Required, StringLength(50)] string Key,
    [Required, StringLength(100)] string Name,
    [StringLength(50)] string? Version,
    bool Unknown = false);

public record ScanUploadRequest(
    [Required, StringLength(100)] string MachineName,
    [Required, StringLength(300)] string OsInfo,
    [Required, MaxLength(200)] List<ScannedSoftware> Software);

public record ScanUploadResponse(int ScanId);

public record RequiredSoftware(string Key, string RequiredVersion, string VersionRule);

public record EnvVariable(string Name, string Value)
{
    // Keeps values out of anything that prints the record.
    public override string ToString() => Name;
}

/// <summary>Parameters for one approved task. Contains data only, never commands.</summary>
public record AgentTask(
    int TaskId,
    string ActionType,
    string Title,
    string? SoftwareKey,
    string? TargetVersion,
    string? VersionRule,
    string? RepositoryUrl,
    string? Branch,
    string? ProjectFolder,
    string? RepositoryFolder,
    string? DependencyType,
    string? SettingKey,
    List<RequiredSoftware>? Verify,
    List<EnvVariable>? EnvironmentVariables = null,
    string? WorkingFolder = null,
    bool OverwriteLocalValues = false,
    bool RemoveManagedVariables = false);

public record TaskResultRequest(
    [Required, RegularExpression("^(Completed|Failed|Skipped)$")] string Status,
    string? Output,
    string? Error,
    int? ExitCode,
    [StringLength(50)] string? DetectedVersion,
    List<ScannedSoftware>? VerifiedSoftware,
    DateTime StartedAt,
    DateTime CompletedAt);
