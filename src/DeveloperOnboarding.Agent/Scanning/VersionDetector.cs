using System.Text.RegularExpressions;
using DeveloperOnboarding.Agent.Execution;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Scanning;

public interface IVersionDetector
{
    /// <summary>All installed versions of a catalog entry; empty when it is not installed.</summary>
    Task<IReadOnlyList<string>> DetectAsync(SoftwareDefinition software, CancellationToken cancellationToken);
}

public class VersionDetector : IVersionDetector
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);
    private readonly IProcessRunner _runner;

    public VersionDetector(IProcessRunner runner)
    {
        _runner = runner;
    }

    public async Task<IReadOnlyList<string>> DetectAsync(SoftwareDefinition software, CancellationToken cancellationToken)
    {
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

        var versions = new List<string>();
        foreach (var executable in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var result = await _runner.RunAsync(executable, software.VersionArguments, Timeout, cancellationToken);
            if (result.ExitCode == 0)
            {
                versions.AddRange(Parse(software, result.Output));
            }
        }

        return versions.Distinct().ToList();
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
