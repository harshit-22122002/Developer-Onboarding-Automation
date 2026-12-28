using System.Text.RegularExpressions;
using DeveloperOnboarding.Agent.Execution;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Scanning;

public interface IVersionDetector
{
    /// <summary>All installed versions of a catalog entry; empty when it is not installed.</summary>
    Task<IReadOnlyList<string>> DetectAsync(SoftwareDefinition software, CancellationToken cancellationToken);

    /// <summary>Like DetectAsync, and reports when a check failed so the tool is not mistaken for missing.</summary>
    async Task<Detection> ProbeAsync(SoftwareDefinition software, CancellationToken cancellationToken) =>
        new(await DetectAsync(software, cancellationToken), false);
}

public record Detection(IReadOnlyList<string> Versions, bool Unknown);

public class VersionDetector : IVersionDetector
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);
    private readonly IProcessRunner _runner;

    public VersionDetector(IProcessRunner runner)
    {
        _runner = runner;
    }

    public async Task<IReadOnlyList<string>> DetectAsync(SoftwareDefinition software, CancellationToken cancellationToken) =>
        (await ProbeAsync(software, cancellationToken)).Versions;

    public async Task<Detection> ProbeAsync(SoftwareDefinition software, CancellationToken cancellationToken)
    {
        // The docker command reports the engine version, while the installer is versioned by Docker Desktop.
        if (software.Key == SoftwareCatalog.Docker && InstalledApps.DockerDesktopVersion() is { } desktop)
        {
            return new Detection(new[] { desktop }, false);
        }

        if (!software.HasCommand)
        {
            return new Detection(InstalledApps.DesktopVersions(software.Key), false);
        }

        var paths = new List<string>();
        var onPath = CommandLocator.Find(software.Command);
        if (onPath is not null)
        {
            paths.Add(onPath);
        }

        if (software.Key == SoftwareCatalog.Python)
        {
            paths.AddRange(await FindSideBySidePythonsAsync(cancellationToken));
        }
        else if (software.Key == SoftwareCatalog.MySql)
        {
            paths.AddRange(FindMySqlServers());
        }
        else if (software.Key is SoftwareCatalog.Java or SoftwareCatalog.PostgreSql)
        {
            paths.AddRange(InstalledApps.KnownExecutables(software.Key));
        }

        if (paths.Count == 0)
        {
            paths.AddRange(InstalledApps.KnownExecutables(software.Key).Take(1));
        }

        var versions = new List<string>();
        var failed = false;
        foreach (var executable in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var result = await _runner.RunAsync(executable, software.VersionArguments, Timeout, cancellationToken);
            // Older Java versions print their version to the error stream.
            var output = software.Key == SoftwareCatalog.Java && string.IsNullOrWhiteSpace(result.Output) ? result.Error : result.Output;
            var parsed = result.ExitCode == 0 ? Parse(software, output) : Array.Empty<string>();
            versions.AddRange(parsed);
            // The Windows Store alias for python fails when Python is not installed.
            var storeAlias = executable.Contains(@"\Microsoft\WindowsApps\", StringComparison.OrdinalIgnoreCase);
            if (parsed.Count == 0 && !storeAlias && (result.ExitCode != 0 || software.Key != SoftwareCatalog.DotNetSdk))
            {
                failed = true;
            }
        }

        if (versions.Count == 0)
        {
            versions.AddRange(InstalledApps.RegistryVersions(software.Key));
        }

        var found = versions.Distinct().ToList();
        return new Detection(found, found.Count == 0 && failed);
    }

    /// <summary>Only one Python is on PATH; the "py" launcher knows about all of them.</summary>
    private async Task<IReadOnlyList<string>> FindSideBySidePythonsAsync(CancellationToken cancellationToken)
    {
        var launcher = CommandLocator.Find("py");
        if (launcher is null)
        {
            return Array.Empty<string>();
        }

        var result = await _runner.RunAsync(launcher, new[] { "-0p" }, Timeout, cancellationToken);
        return result.ExitCode == 0 ? ParseLauncherPaths(result.Output) : Array.Empty<string>();
    }

    /// <summary>Reads lines such as <c> -V:3.13 *        C:\Python313\python.exe</c>.</summary>
    public static IReadOnlyList<string> ParseLauncherPaths(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Regex.Match(line.TrimEnd(), @"[A-Za-z]:\\.*\.exe$"))
            .Where(match => match.Success)
            .Select(match => match.Value)
            .ToList();

    /// <summary><c>dotnet --list-sdks</c> prints one SDK per line; other tools print a single version.</summary>
    public static IReadOnlyList<string> Parse(SoftwareDefinition software, string output)
    {
        if (software.Key == SoftwareCatalog.DotNetSdk)
        {
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(VersionRules.ExtractVersion)
                .OfType<string>()
                .ToList();
        }

        if (software.Key == SoftwareCatalog.MySql)
        {
            // The output starts with the program's path, e.g. "...\MySQL Server 8.0\bin\mysql.exe  Ver 8.0.44 for Win64".
            var match = Regex.Match(output, @"Distrib\s+(\d+(\.\d+){1,3})");
            match = match.Success ? match : Regex.Match(output, @"Ver\s+(\d+(\.\d+){1,3})");
            if (match.Success)
            {
                return new[] { match.Groups[1].Value };
            }
        }

        var version = VersionRules.ExtractVersion(output);
        if (software.Key == SoftwareCatalog.Java && version?.StartsWith("1.8", StringComparison.Ordinal) == true)
        {
            // Java 8 reports itself as 1.8.0.
            version = version[2..];
        }

        return version is null ? Array.Empty<string>() : new[] { version };
    }

    /// <summary>MySQL does not add itself to PATH, and several server versions can be installed.</summary>
    private static IEnumerable<string> FindMySqlServers()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MySQL");
        return !Directory.Exists(root)
            ? Array.Empty<string>()
            : Directory.GetDirectories(root, "MySQL Server *")
                .OrderByDescending(directory => directory)
                .Select(directory => Path.Combine(directory, "bin", "mysql.exe"))
                .Where(File.Exists)
                .ToList();
    }
}
