namespace DeveloperOnboarding.Shared;

/// <param name="WingetId">Approved package identifier. "{major}" is replaced with the required major version.</param>
/// <param name="VersionedWingetId">Used instead of WingetId when a version is required, if winget publishes one package per
/// version line. "{major}" and "{minor}" are replaced with the required parts.</param>
/// <param name="SideBySide">True when versions can be installed next to each other. Otherwise an older version cannot
/// replace a newer one until the newer one is uninstalled.</param>
/// <param name="Command">Command that reports the version. Empty for desktop apps that are found in Windows' installed apps.</param>
/// <param name="PackagesByMajor">Package for each major version, when winget names them differently.</param>
/// <param name="InstallSpaceMb">Free disk space needed to install. 0 uses the agent's default.</param>
public record SoftwareDefinition(
    string Key,
    string Name,
    string WingetId,
    string ApprovedSource,
    string Command,
    string[] VersionArguments,
    string? VersionedWingetId = null,
    bool SideBySide = false,
    VersionRange? Available = null,
    IReadOnlyDictionary<int, string>? PackagesByMajor = null,
    int InstallSpaceMb = 0)
{
    public bool HasCommand => Command.Length > 0;
}

/// <summary>Versions the approved installer is known to provide. Update these as new releases appear.</summary>
public record VersionRange(string Oldest, string Newest, int[]? Majors = null)
{
    public string Describe() => Majors is null
        ? $"{Oldest} to {(Newest.Contains('.') ? Newest : $"{Newest}.x")}"
        : $"major versions {string.Join(", ", Majors)}";

    public bool Provides(string version, string rule)
    {
        var major = VersionRules.Major(version);
        if (major is null)
        {
            return false;
        }

        if (Majors is not null)
        {
            // A minimum below the newest release can always be met by a newer package.
            return rule == VersionRules.Minimum ? major <= Majors.Max() : Majors.Contains(major.Value);
        }

        // A major-only upper bound accepts every release of that major version.
        var tooNew = Newest.Contains('.')
            ? !VersionRules.IsSatisfied(Newest, version, VersionRules.Minimum)
            : major > VersionRules.Major(Newest);
        if (tooNew)
        {
            return false;
        }

        return rule == VersionRules.Minimum
            || VersionRules.IsSatisfied(version, Oldest, VersionRules.Minimum)
            || VersionRules.IsSatisfied(Oldest, version, VersionRules.Exact);
    }
}

public record SettingDefinition(string Key, string Name, string Description);

/// <summary>
/// Allowlist shared by the backend and the Local Agent. The agent never accepts package
/// identifiers or commands from the server; it resolves them from this catalog by key.
/// </summary>
public static class SoftwareCatalog
{
    public const string NodeJs = "nodejs";
    /// <summary>Current Node.js LTS major. Requirements at or above this use the LTS winget package.</summary>
    public const int NodeLtsMajor = 26;
    public const string DotNetSdk = "dotnet-sdk";
    public const string Git = "git";
    public const string MySql = "mysql";
    public const string VsCode = "vscode";
    public const string Python = "python";
    public const string Docker = "docker";
    public const string Java = "java";
    public const string Go = "go";
    public const string PostgreSql = "postgresql";
    public const string SqlServer = "sqlserver";
    public const string Redis = "redis";
    public const string VisualStudio = "visualstudio";
    public const string IntelliJ = "intellij";
    public const string PyCharm = "pycharm";
    public const string Rider = "rider";
    public const string WebStorm = "webstorm";
    public const string Postman = "postman";
    public const string Yarn = "yarn";
    public const string Pnpm = "pnpm";

    public static readonly IReadOnlyList<SoftwareDefinition> Software = new[]
    {
        new SoftwareDefinition(NodeJs, "Node.js", "OpenJS.NodeJS.LTS", "nodejs.org LTS (winget)", "node", new[] { "--version" }, VersionedWingetId: "OpenJS.NodeJS.{major}",
            Available: new VersionRange("4", "26", new[] { 4, 6, 7, 8, 10, 12, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 26 })),
        new SoftwareDefinition(DotNetSdk, ".NET SDK", "Microsoft.DotNet.SDK.{major}", "Microsoft (winget)", "dotnet", new[] { "--list-sdks" }, SideBySide: true,
            Available: new VersionRange("5", "11", new[] { 5, 6, 7, 8, 9, 10, 11 })),
        new SoftwareDefinition(Git, "Git", "Git.Git", "Git for Windows (winget)", "git", new[] { "--version" },
            Available: new VersionRange("2.24", "2")),
        new SoftwareDefinition(MySql, "MySQL", "Oracle.MySQL", "Oracle MySQL (winget)", "mysql", new[] { "--version" }, SideBySide: true,
            Available: new VersionRange("8.0", "8.4")),
        new SoftwareDefinition(VsCode, "Visual Studio Code", "Microsoft.VisualStudioCode", "Microsoft (winget)", "code", new[] { "--version" },
            Available: new VersionRange("1.56", "1")),
        new SoftwareDefinition(Python, "Python", "Python.Python.3.13", "python.org (winget)", "python", new[] { "--version" }, VersionedWingetId: "Python.Python.{major}.{minor}", SideBySide: true,
            Available: new VersionRange("3.0", "3.15")),
        new SoftwareDefinition(Docker, "Docker Desktop", "Docker.DockerDesktop", "Docker (winget)", "docker", new[] { "--version" },
            Available: new VersionRange("2.3", "4"), InstallSpaceMb: 4096),
        new SoftwareDefinition(Java, "Java (JDK)", "EclipseAdoptium.Temurin.21.JDK", "Eclipse Temurin (winget)", "javac", new[] { "-version" },
            VersionedWingetId: "EclipseAdoptium.Temurin.{major}.JDK", SideBySide: true,
            Available: new VersionRange("8", "25", new[] { 8, 11, 17, 21, 25 })),
        new SoftwareDefinition(Go, "Go", "GoLang.Go", "Go (winget)", "go", new[] { "version" },
            Available: new VersionRange("1.17", "1")),
        new SoftwareDefinition(PostgreSql, "PostgreSQL", "PostgreSQL.PostgreSQL.17", "PostgreSQL (winget)", "psql", new[] { "--version" },
            VersionedWingetId: "PostgreSQL.PostgreSQL.{major}", SideBySide: true,
            Available: new VersionRange("13", "18", new[] { 13, 14, 15, 16, 17, 18 })),
        new SoftwareDefinition(SqlServer, "SQL Server Express", "Microsoft.SQLServer.2025.Express", "Microsoft (winget)", "", [],
            SideBySide: true, Available: new VersionRange("15", "17", new[] { 15, 16, 17 }), InstallSpaceMb: 4096,
            PackagesByMajor: new Dictionary<int, string>
            {
                [15] = "Microsoft.SQLServer.2019.Express",
                [16] = "Microsoft.SQLServer.2022.Express",
                [17] = "Microsoft.SQLServer.2025.Express"
            }),
        new SoftwareDefinition(Redis, "Redis (Memurai Developer)", "Memurai.MemuraiDeveloper", "Memurai (winget)", "memurai", new[] { "--version" },
            Available: new VersionRange("2.0", "4")),
        new SoftwareDefinition(VisualStudio, "Visual Studio Community", "Microsoft.VisualStudio.Community", "Microsoft (winget)", "", [],
            SideBySide: true, Available: new VersionRange("17", "18", new[] { 17, 18 }), InstallSpaceMb: 8192,
            PackagesByMajor: new Dictionary<int, string>
            {
                [17] = "Microsoft.VisualStudio.2022.Community",
                [18] = "Microsoft.VisualStudio.Community"
            }),
        new SoftwareDefinition(IntelliJ, "IntelliJ IDEA", "JetBrains.IntelliJIDEA", "JetBrains (winget)", "", [],
            Available: new VersionRange("2025.3", "2026"), InstallSpaceMb: 4096),
        new SoftwareDefinition(PyCharm, "PyCharm", "JetBrains.PyCharm", "JetBrains (winget)", "", [],
            Available: new VersionRange("2025.1", "2026"), InstallSpaceMb: 4096),
        new SoftwareDefinition(Rider, "JetBrains Rider", "JetBrains.Rider", "JetBrains (winget)", "", [],
            Available: new VersionRange("2021.2", "2026"), InstallSpaceMb: 4096),
        new SoftwareDefinition(WebStorm, "WebStorm", "JetBrains.WebStorm", "JetBrains (winget)", "", [],
            Available: new VersionRange("2020.3", "2026"), InstallSpaceMb: 4096),
        new SoftwareDefinition(Postman, "Postman", "Postman.Postman", "Postman (winget)", "", [],
            Available: new VersionRange("9.31", "12")),
        new SoftwareDefinition(Yarn, "Yarn", "Yarn.Yarn", "Yarn (winget)", "yarn", new[] { "--version" },
            Available: new VersionRange("1.22", "1")),
        new SoftwareDefinition(Pnpm, "pnpm", "pnpm.pnpm", "pnpm (winget)", "pnpm", new[] { "--version" },
            Available: new VersionRange("6.12", "12"))
    };

    public static readonly IReadOnlyList<SettingDefinition> Settings = new[]
    {
        new SettingDefinition("git.longpaths", "Git long paths", "Sets git config --global core.longpaths true."),
        new SettingDefinition("git.autocrlf", "Git line endings", "Sets git config --global core.autocrlf true."),
        new SettingDefinition("dotnet.telemetry-optout", ".NET telemetry opt-out", "Sets the user variable DOTNET_CLI_TELEMETRY_OPTOUT=1.")
    };

    public static SoftwareDefinition? FindSoftware(string? key) =>
        Software.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));

    public static SettingDefinition? FindSetting(string? key) =>
        Settings.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
}
