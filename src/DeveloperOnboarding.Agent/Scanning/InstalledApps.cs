using System.Diagnostics;
using System.Text.RegularExpressions;
using DeveloperOnboarding.Shared;
using Microsoft.Win32;

namespace DeveloperOnboarding.Agent.Scanning;

/// <summary>Finds software that is installed but missing from PATH.</summary>
public static class InstalledApps
{
    private static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    private static string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static IEnumerable<string> KnownExecutables(string key)
    {
        IEnumerable<string> candidates = key switch
        {
            SoftwareCatalog.Git => new[] { Path.Combine(ProgramFiles, @"Git\cmd\git.exe"), Path.Combine(ProgramFilesX86, @"Git\cmd\git.exe"), Path.Combine(LocalAppData, @"Programs\Git\cmd\git.exe") },
            SoftwareCatalog.NodeJs => new[] { Path.Combine(ProgramFiles, @"nodejs\node.exe"), Path.Combine(LocalAppData, @"Programs\nodejs\node.exe") },
            SoftwareCatalog.DotNetSdk => new[] { Path.Combine(ProgramFiles, @"dotnet\dotnet.exe"), Path.Combine(LocalAppData, @"Microsoft\dotnet\dotnet.exe") },
            SoftwareCatalog.VsCode => new[] { Path.Combine(LocalAppData, @"Programs\Microsoft VS Code\bin\code.cmd"), Path.Combine(ProgramFiles, @"Microsoft VS Code\bin\code.cmd") },
            SoftwareCatalog.Python => PythonExecutables(),
            SoftwareCatalog.Docker => new[] { Path.Combine(ProgramFiles, @"Docker\Docker\resources\bin\docker.exe") },
            _ => Array.Empty<string>()
        };
        return candidates.Where(File.Exists);
    }

    private static IEnumerable<string> PythonExecutables() =>
        new[] { Path.Combine(LocalAppData, @"Programs\Python"), ProgramFiles }
            .Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateDirectories(root, "Python3*"))
            .OrderByDescending(directory => directory, StringComparer.OrdinalIgnoreCase)
            .Select(directory => Path.Combine(directory, "python.exe"));

    public static string? DockerDesktopVersion()
    {
        var registered = RegistryVersions(SoftwareCatalog.Docker).FirstOrDefault();
        if (registered is not null)
        {
            return registered;
        }

        var executable = Path.Combine(ProgramFiles, @"Docker\Docker\Docker Desktop.exe");
        return File.Exists(executable) ? VersionRules.ExtractVersion(FileVersionInfo.GetVersionInfo(executable).ProductVersion) : null;
    }

    /// <summary>Versions listed in Windows' installed apps.</summary>
    public static IReadOnlyList<string> RegistryVersions(string key)
    {
        var versions = new List<string>();
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null)
                {
                    continue;
                }

                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var app = uninstall.OpenSubKey(name);
                    var version = FromRegistryEntry(key, app?.GetValue("DisplayName") as string, app?.GetValue("DisplayVersion") as string);
                    if (version is not null)
                    {
                        versions.Add(version);
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // An unreadable registry hive only removes this fallback.
            }
        }

        return versions.Distinct().ToList();
    }

    public static string? FromRegistryEntry(string key, string? displayName, string? displayVersion)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var name = displayName.Trim();
        string? Embedded(string pattern) => Regex.Match(name, pattern, RegexOptions.IgnoreCase) is { Success: true } match ? match.Groups[1].Value : null;
        string? Listed(string pattern) => Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase) ? VersionRules.ExtractVersion(displayVersion) : null;

        return key switch
        {
            SoftwareCatalog.Git => Listed(@"^Git( version [\d.]+)?$"),
            SoftwareCatalog.NodeJs => Listed(@"^Node\.js$"),
            SoftwareCatalog.VsCode => Listed(@"^Microsoft Visual Studio Code( \(User\))?$"),
            SoftwareCatalog.Docker => Listed(@"^Docker Desktop$"),
            SoftwareCatalog.MySql => Listed(@"^MySQL Server [\d.]+$"),
            SoftwareCatalog.Python => Embedded(@"^Python (\d+\.\d+\.\d+)( \(\d+-bit\))?$"),
            SoftwareCatalog.DotNetSdk => Embedded(@"^Microsoft \.NET SDK (\d+\.\d+\.\d+)"),
            _ => null
        };
    }
}
