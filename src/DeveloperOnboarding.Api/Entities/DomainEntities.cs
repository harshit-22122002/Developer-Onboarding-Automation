using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Entities;

public static class RoleNames
{
    public const string Admin = "Admin";
    public const string Developer = "Developer";
    public const string Agent = "Agent";
}

public class Role
{
    public int RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public ICollection<User> Users { get; set; } = new List<User>();
}

public class User
{
    public int UserId { get; set; }
    public int RoleId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    /// <summary>Raised when credentials change, which ends every session issued before.</summary>
    public int SessionVersion { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }
    public bool EmailVerified { get; set; } = true;

    /// <summary>Set when an administrator chose the password; the owner must replace it before doing anything else.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>True until an invited developer has chosen a password.</summary>
    public bool InvitationPending { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Role Role { get; set; } = null!;
    public Developer? Developer { get; set; }
}

public class Developer
{
    public const string Pending = "Pending";
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";

    public int DeveloperId { get; set; }
    public int UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string EmployeeCode { get; set; } = string.Empty;
    public string OnboardingStatus { get; set; } = Pending;
    public string PhoneNumber { get; set; } = string.Empty;
    public string JobTitle { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Team { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string EmploymentType { get; set; } = string.Empty;
    public DateOnly? StartDate { get; set; }
    public string ManagerName { get; set; } = string.Empty;
    public string ManagerEmail { get; set; } = string.Empty;
    public int OverdueReminders { get; set; }
    public DateTime? LastReminderAt { get; set; }
    public int Revision { get; set; }
    public User User { get; set; } = null!;
    public ICollection<DeveloperProject> DeveloperProjects { get; set; } = new List<DeveloperProject>();
    public ICollection<Device> Devices { get; set; } = new List<Device>();
    public ICollection<SetupPlan> SetupPlans { get; set; } = new List<SetupPlan>();
}

public class Project
{
    public int ProjectId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Instructions { get; set; } = string.Empty;
    public bool IsArchived { get; set; }

    /// <summary>Workspace folder assigned once, so renaming keeps it and an archived project's folder is never reused.</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>Raised on every edit so a stale form cannot overwrite someone else's change.</summary>
    public int Revision { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<DeveloperProject> DeveloperProjects { get; set; } = new List<DeveloperProject>();
    public ICollection<Repository> Repositories { get; set; } = new List<Repository>();
    public ICollection<ProjectRequirement> Requirements { get; set; } = new List<ProjectRequirement>();
    public ICollection<EnvironmentVariable> EnvironmentVariables { get; set; } = new List<EnvironmentVariable>();
    public ICollection<SetupPlan> SetupPlans { get; set; } = new List<SetupPlan>();

    public string GetWorkspaceFolder() => string.IsNullOrEmpty(FolderName) ? InputRules.ToFolderName(Name) : FolderName;
}

public class DeveloperProject
{
    public int DeveloperId { get; set; }
    public int ProjectId { get; set; }
    public DateTime AssignedOn { get; set; } = DateTime.UtcNow;
    public Developer Developer { get; set; } = null!;
    public Project Project { get; set; } = null!;
}

public class Repository
{
    public int RepositoryId { get; set; }
    public int ProjectId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Branch { get; set; } = "main";
    public string DependencyType { get; set; } = DependencyTypes.None;

    /// <summary>Folder inside the repository that holds the dependency file. Empty for the root.</summary>
    public string WorkingFolder { get; set; } = string.Empty;

    /// <summary>Private repositories get Git setup and an access check before cloning.</summary>
    public bool IsPrivate { get; set; }
    public int Revision { get; set; }
    public Project Project { get; set; } = null!;
}

/// <summary>A project requirement: either software from the catalog or an allowlisted environment setting.</summary>
public class ProjectRequirement
{
    public const string SoftwareCategory = "Software";
    public const string SettingCategory = "Setting";

    public int RequirementId { get; set; }
    public int ProjectId { get; set; }
    public string Category { get; set; } = SoftwareCategory;
    public string SoftwareKey { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public string RequiredVersion { get; set; } = string.Empty;
    public string VersionRule { get; set; } = VersionRules.Minimum;
    public string ApprovedSource { get; set; } = string.Empty;
    public int Revision { get; set; }
    public Project Project { get; set; } = null!;
}

/// <summary>A value the Local Agent writes into the project's .env file.</summary>
public class EnvironmentVariable
{
    public int EnvironmentVariableId { get; set; }
    public int ProjectId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Encrypted with ASP.NET Core Data Protection.</summary>
    public string ProtectedValue { get; set; } = string.Empty;
    public int Revision { get; set; }
    public Project Project { get; set; } = null!;
}

public class PairingCode
{
    public int PairingCodeId { get; set; }
    public int DeveloperId { get; set; }
    public string CodeHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public Developer Developer { get; set; } = null!;
}

public class Device
{
    public int DeviceId { get; set; }
    public int DeveloperId { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string SecretHash { get; set; } = string.Empty;
    public DateTime RegisteredAt { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedAt { get; set; }
    public DateTime? ScanRequestedAt { get; set; }
    public DateTime? ComplianceCheckedAt { get; set; }

    /// <summary>Requirements of finished projects that the latest scan no longer meets, one per line.</summary>
    public string ComplianceIssues { get; set; } = string.Empty;
    public Developer Developer { get; set; } = null!;
    public AgentConnection? Connection { get; set; }
    public ICollection<EnvironmentScan> EnvironmentScans { get; set; } = new List<EnvironmentScan>();
}

public class AgentConnection
{
    /// <summary>A device is shown as connected while its last heartbeat is newer than this.</summary>
    public static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromMinutes(2);

    public int ConnectionId { get; set; }
    public int DeviceId { get; set; }
    public DateTime ConnectedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastHeartbeat { get; set; } = DateTime.UtcNow;
    public string AgentVersion { get; set; } = string.Empty;
    public Device Device { get; set; } = null!;
}

public class EnvironmentScan
{
    public int ScanId { get; set; }
    public int DeviceId { get; set; }
    public DateTime ScannedAt { get; set; } = DateTime.UtcNow;
    public string MachineName { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public Device Device { get; set; } = null!;
    public ICollection<InstalledSoftware> InstalledSoftware { get; set; } = new List<InstalledSoftware>();
}

public class InstalledSoftware
{
    public int InstalledSoftwareId { get; set; }
    public int ScanId { get; set; }
    public string SoftwareKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Status { get; set; } = SoftwareStatuses.Installed;
    public EnvironmentScan Scan { get; set; } = null!;
}

public class SetupPlan
{
    public const string Active = "Active";
    public const string Superseded = "Superseded";

    public int PlanId { get; set; }
    public int ProjectId { get; set; }
    public int DeveloperId { get; set; }
    public int ScanId { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Status { get; set; } = Active;

    /// <summary>Why the plan no longer reflects its project. Null while it is current.</summary>
    public string? OutdatedReason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Project Project { get; set; } = null!;
    public Developer Developer { get; set; } = null!;
    public EnvironmentScan Scan { get; set; } = null!;
    public ICollection<OnboardingTask> Tasks { get; set; } = new List<OnboardingTask>();
}

public partial class OnboardingTask
{
    public int TaskId { get; set; }
    public int PlanId { get; set; }
    public int Sequence { get; set; }
    public string ActionType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string? SoftwareKey { get; set; }
    public string? CurrentVersion { get; set; }
    public string? TargetVersion { get; set; }
    public string? VersionRule { get; set; }
    public int? RepositoryId { get; set; }
    public string? RepositoryUrl { get; set; }
    public string? Branch { get; set; }
    public string? DependencyType { get; set; }
    public string? SettingKey { get; set; }

    /// <summary>The developer's Git identity as shown for approval.</summary>
    public string? GitName { get; set; }
    public string? GitEmail { get; set; }

    /// <summary>Fingerprint of the environment variables a WriteEnvFile task was built from.</summary>
    public string? EnvironmentVariablesHash { get; set; }

    /// <summary>Variable names sent to the agent when this .env task was dispatched.</summary>
    public string? DispatchedVariableNames { get; set; }
    public string? WorkingFolder { get; set; }
    public string? RepositoryFolder { get; set; }

    /// <summary>A tool the plan added because a repository needs it, without a project requirement.</summary>
    public bool IsPrerequisite { get; set; }
    public bool OverwriteLocalValues { get; set; }
    public bool RemoveManagedVariables { get; set; }
    public string Status { get; set; } = TaskStates.Pending;

    /// <summary>Why the system skipped or reset this task.</summary>
    public string? StatusNote { get; set; }

    /// <summary>Hash of the executable parameters. Approvals only count while it matches.</summary>
    public string ParametersHash { get; set; } = string.Empty;

    /// <summary>Comma separated sequence numbers that must not be blocked before this task can run.</summary>
    public string DependsOn { get; set; } = string.Empty;

    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    /// <summary>Set, by the computer's clock, while the task waits for Windows to restart.</summary>
    public DateTime? RestartPendingSince { get; set; }

    /// <summary>A task resumes on its own only once.</summary>
    public bool ResumedAfterRestart { get; set; }
    public SetupPlan Plan { get; set; } = null!;
    public ICollection<TaskApproval> Approvals { get; set; } = new List<TaskApproval>();
    public ICollection<TaskExecutionLog> ExecutionLogs { get; set; } = new List<TaskExecutionLog>();
}

public class TaskApproval
{
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    public int ApprovalId { get; set; }
    public int TaskId { get; set; }
    public int DeveloperId { get; set; }
    public string Decision { get; set; } = string.Empty;
    public string ParametersHash { get; set; } = string.Empty;
    public string? Comment { get; set; }
    public DateTime DecidedAt { get; set; } = DateTime.UtcNow;
    public OnboardingTask Task { get; set; } = null!;
    public Developer Developer { get; set; } = null!;
}

public class TaskExecutionLog
{
    public int LogId { get; set; }
    public int TaskId { get; set; }
    public int DeviceId { get; set; }
    public string Result { get; set; } = string.Empty;
    public string Output { get; set; } = string.Empty;
    public string? ErrorText { get; set; }
    public int? ExitCode { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? AnalysisCause { get; set; }
    public string? AnalysisSteps { get; set; }
    public string? AnalysisSource { get; set; }
    public OnboardingTask Task { get; set; } = null!;
    public Device Device { get; set; } = null!;
}

/// <summary>An email queued for the Nodemailer service, or the record of one already handled.</summary>
public class EmailNotification
{
    public const string Pending = "Pending";
    public const string Sent = "Sent";
    public const string Previewed = "Previewed";
    public const string Failed = "Failed";

    public int EmailNotificationId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Recipient { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;

    /// <summary>Encrypted one-time link, added only while the email is delivered.</summary>
    public string? ProtectedLink { get; set; }
    public string Status { get; set; } = Pending;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }

    public void Requeue()
    {
        Status = Pending;
        Attempts = 0;
        LastError = null;
        NextAttemptAt = DateTime.UtcNow;
    }
}
