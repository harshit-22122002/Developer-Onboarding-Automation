namespace DeveloperOnboarding.Shared;

/// <summary>Task lifecycle states defined by the project specification.</summary>
public static class TaskStates
{
    public const string Pending = "Pending";
    public const string AwaitingApproval = "AwaitingApproval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Skipped = "Skipped";

    public static readonly string[] All = { Pending, AwaitingApproval, Approved, Rejected, Running, Completed, Failed, Skipped };

    /// <summary>States that still expect a decision or an execution.</summary>
    public static readonly string[] Open = { Pending, AwaitingApproval, Approved, Running };
}

/// <summary>The only operations the Local Agent is allowed to execute.</summary>
public static class TaskActions
{
    public const string InstallSoftware = "InstallSoftware";
    public const string UpdateSoftware = "UpdateSoftware";
    public const string CloneRepository = "CloneRepository";
    public const string InstallDependencies = "InstallDependencies";
    public const string ConfigureSetting = "ConfigureSetting";
    public const string WriteEnvFile = "WriteEnvFile";
    public const string VerifyEnvironment = "VerifyEnvironment";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        InstallSoftware, UpdateSoftware, CloneRepository, InstallDependencies, ConfigureSetting, WriteEnvFile, VerifyEnvironment
    };
}

/// <summary>Reported when a .env file holds local values that differ from the project's.</summary>
public static class EnvConflict
{
    public const int ExitCode = 4090;
    public const string Note = "Local .env values differ from the project's values.";
}

public static class DependencyTypes
{
    public const string None = "None";
    public const string Npm = "Npm";
    public const string DotNet = "DotNet";

    public static readonly string[] All = { None, Npm, DotNet };
}

public static class SoftwareStatuses
{
    public const string Installed = "Installed";
    public const string Outdated = "Outdated";
    public const string Missing = "Missing";

    /// <summary>The version check failed, so it is not known whether the tool is installed.</summary>
    public const string Unknown = "Unknown";
}
