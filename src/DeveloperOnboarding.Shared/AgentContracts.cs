using System.ComponentModel.DataAnnotations;

namespace DeveloperOnboarding.Shared;

/// <summary>Headers carrying the device-specific credential issued at registration.</summary>
public static class DeviceHeaders
{
    public const string DeviceId = "X-Device-Id";
    public const string DeviceKey = "X-Device-Key";
}

public record RegisterDeviceRequest(
    [Required(ErrorMessage = "Enter a pairing code."), StringLength(20, ErrorMessage = "Pairing code is invalid or has expired. Generate a new code.")] string PairingCode,
    [Required(ErrorMessage = "The computer name is missing."), StringLength(100, ErrorMessage = "The computer name can be at most 100 characters.")] string MachineName,
    [Required(ErrorMessage = "The operating system is missing."), StringLength(200, ErrorMessage = "The operating system name can be at most 200 characters.")] string OperatingSystem,
    [StringLength(30, ErrorMessage = "The agent version can be at most 30 characters.")] string? AgentVersion,
    bool ReplaceExisting = false);

public record RegisterDeviceResponse(int DeviceId, string DeviceKey);

public record HeartbeatRequest([StringLength(30, ErrorMessage = "The agent version can be at most 30 characters.")] string? AgentVersion);

public record HeartbeatResponse(bool ScanRequested);

public record ScannedSoftware(
    [Required(ErrorMessage = "A scanned software key is missing."), StringLength(50, ErrorMessage = "A scanned software key is too long.")] string Key,
    [Required(ErrorMessage = "A scanned software name is missing."), StringLength(100, ErrorMessage = "A scanned software name is too long.")] string Name,
    [StringLength(50, ErrorMessage = "A scanned software version is too long.")] string? Version,
    bool Unknown = false);

public record ScanUploadRequest(
    [Required(ErrorMessage = "The computer name is missing."), StringLength(100, ErrorMessage = "The computer name can be at most 100 characters.")] string MachineName,
    [Required(ErrorMessage = "The operating system is missing."), StringLength(300, ErrorMessage = "The operating system details can be at most 300 characters.")] string OsInfo,
    [Required(ErrorMessage = "The scan has no software list."), MaxLength(200, ErrorMessage = "A scan can include at most 200 software entries.")] List<ScannedSoftware> Software);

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
    bool RemoveManagedVariables = false,
    string? GitName = null,
    string? GitEmail = null);

public record TaskResultRequest(
    [Required(ErrorMessage = "The task result is missing."), RegularExpression("^(Completed|Failed|Skipped)$", ErrorMessage = "The task result must be Completed, Failed or Skipped.")] string Status,
    string? Output,
    string? Error,
    int? ExitCode,
    [StringLength(50, ErrorMessage = "The detected version is too long.")] string? DetectedVersion,
    [MaxLength(200, ErrorMessage = "A result can include at most 200 software entries.")] List<ScannedSoftware>? VerifiedSoftware,
    DateTime StartedAt,
    DateTime CompletedAt,
    bool RestartRequired = false);

/// <param name="BootedAt">When Windows last started, by the computer's own clock.</param>
public record ResumeRequest(DateTime BootedAt);

public record ResumeResponse(int Resumed, bool WaitingForRestart);

/// <summary>A workspace folder whose .env file the agent wrote. No repository folder means the project folder.</summary>
public record CleanupFolder(string ProjectFolder, string? RepositoryFolder);

public record CleanupRequest(List<CleanupFolder> Folders);

public record CleanupResult(
    bool Succeeded,
    [Range(0, 100000, ErrorMessage = "The number of removed variables is invalid.")] int RemovedVariables,
    [StringLength(400, ErrorMessage = "The cleanup note can be at most 400 characters.")] string? Note);
