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
    public const string SetGitIdentity = "SetGitIdentity";
    public const string CreateSshKey = "CreateSshKey";
    public const string CheckRepositoryAccess = "CheckRepositoryAccess";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        InstallSoftware, UpdateSoftware, CloneRepository, InstallDependencies, ConfigureSetting, WriteEnvFile, VerifyEnvironment,
        SetGitIdentity, CreateSshKey, CheckRepositoryAccess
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
    public const string Python = "Python";
    public const string Yarn = "Yarn";
    public const string Pnpm = "Pnpm";
    public const string Maven = "Maven";
    public const string Gradle = "Gradle";

    public static readonly IReadOnlyList<DependencyManager> Managers = new[]
    {
        new DependencyManager(Npm, "Install npm dependencies", "Runs npm install in {0}, including its package install scripts.",
            new[] { SoftwareCatalog.NodeJs }, "npm install", "package.json"),
        new DependencyManager(DotNet, "Restore .NET packages", "Runs dotnet restore in {0}.", new[] { SoftwareCatalog.DotNetSdk },
            "dotnet restore", "the .NET solution or project"),
        new DependencyManager(Python, "Install Python dependencies",
            "Creates a .venv virtual environment in {0} and installs the project's packages into it with pip.",
            new[] { SoftwareCatalog.Python }, "Python (pip in .venv)", "requirements.txt or pyproject.toml"),
        new DependencyManager(Yarn, "Install Yarn dependencies", "Runs yarn install in {0}, including its package install scripts.",
            new[] { SoftwareCatalog.NodeJs, SoftwareCatalog.Yarn }, "yarn install", "package.json"),
        new DependencyManager(Pnpm, "Install pnpm dependencies", "Runs pnpm install in {0}, including its package install scripts.",
            new[] { SoftwareCatalog.NodeJs, SoftwareCatalog.Pnpm }, "pnpm install", "package.json"),
        new DependencyManager(Maven, "Download Maven dependencies",
            "Runs Maven dependency resolution in {0} with the repository's Maven wrapper or an installed Maven.",
            new[] { SoftwareCatalog.Java }, "Maven", "pom.xml"),
        new DependencyManager(Gradle, "Download Gradle dependencies",
            "Runs a Gradle build without tests in {0} with the repository's Gradle wrapper or an installed Gradle.",
            new[] { SoftwareCatalog.Java }, "Gradle", "build.gradle")
    };

    public static readonly string[] All = Managers.Select(manager => manager.Type).Prepend(None).ToArray();

    public static DependencyManager? Find(string? type) => Managers.FirstOrDefault(manager => manager.Type == type);
}

/// <param name="Description">Format string where {0} is the folder the command runs in.</param>
/// <param name="Tools">Catalog software that must be installed first.</param>
public record DependencyManager(string Type, string Title, string Description, string[] Tools, string Label, string DependencyFile);

public static class SoftwareStatuses
{
    public const string Installed = "Installed";
    public const string Outdated = "Outdated";
    public const string Missing = "Missing";

    /// <summary>The version check failed, so it is not known whether the tool is installed.</summary>
    public const string Unknown = "Unknown";
}
