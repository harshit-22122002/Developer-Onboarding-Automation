namespace DeveloperOnboarding.Shared;

/// <param name="WingetId">Approved package identifier. "{major}" is replaced with the required major version.</param>
/// <param name="VersionedWingetId">Used instead of WingetId when a version is required, if winget publishes one package per
/// version line. "{major}" and "{minor}" are replaced with the required parts.</param>
/// <param name="SideBySide">True when versions can be installed next to each other. Otherwise an older version cannot
/// replace a newer one until the newer one is uninstalled.</param>
public record SoftwareDefinition(
    string Key,
    string Name,
    string WingetId,
    string ApprovedSource,
    string Command,
    string[] VersionArguments,
    string? VersionedWingetId = null,
    bool SideBySide = false);

public record SettingDefinition(string Key, string Name, string Description);

/// <summary>
/// Allowlist shared by the backend and the Local Agent. The agent never accepts package
/// identifiers or commands from the server; it resolves them from this catalog by key.
/// </summary>
public static class SoftwareCatalog
{
    public const string NodeJs = "nodejs";
    public const string DotNetSdk = "dotnet-sdk";
    public const string Git = "git";
    public const string MySql = "mysql";
    public const string VsCode = "vscode";
    public const string Python = "python";
    public const string Docker = "docker";

    public static readonly IReadOnlyList<SoftwareDefinition> Software = new[]
    {
        new SoftwareDefinition(NodeJs, "Node.js", "OpenJS.NodeJS.LTS", "nodejs.org LTS (winget)", "node", new[] { "--version" }, VersionedWingetId: "OpenJS.NodeJS.{major}"),
        new SoftwareDefinition(DotNetSdk, ".NET SDK", "Microsoft.DotNet.SDK.{major}", "Microsoft (winget)", "dotnet", new[] { "--list-sdks" }, SideBySide: true),
        new SoftwareDefinition(Git, "Git", "Git.Git", "Git for Windows (winget)", "git", new[] { "--version" }),
        new SoftwareDefinition(MySql, "MySQL", "Oracle.MySQL", "Oracle MySQL (winget)", "mysql", new[] { "--version" }, SideBySide: true),
        new SoftwareDefinition(VsCode, "Visual Studio Code", "Microsoft.VisualStudioCode", "Microsoft (winget)", "code", new[] { "--version" }),
        new SoftwareDefinition(Python, "Python", "Python.Python.3.13", "python.org (winget)", "python", new[] { "--version" }, VersionedWingetId: "Python.Python.{major}.{minor}", SideBySide: true),
        new SoftwareDefinition(Docker, "Docker Desktop", "Docker.DockerDesktop", "Docker (winget)", "docker", new[] { "--version" })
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
