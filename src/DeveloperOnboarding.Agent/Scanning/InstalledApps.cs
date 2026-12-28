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
            SoftwareCatalog.Java => JavaCompilers(),
            SoftwareCatalog.Go => new[] { Path.Combine(ProgramFiles, @"Go\bin\go.exe") },
            SoftwareCatalog.PostgreSql => InSubfolders(Path.Combine(ProgramFiles, "PostgreSQL"), @"bin\psql.exe"),
            SoftwareCatalog.Redis => new[] { Path.Combine(ProgramFiles, @"Memurai\memurai.exe") },
            SoftwareCatalog.Yarn => new[] { Path.Combine(ProgramFilesX86, @"Yarn\bin\yarn.cmd"), Path.Combine(ProgramFiles, @"Yarn\bin\yarn.cmd") },
            SoftwareCatalog.Pnpm => new[] { Path.Combine(LocalAppData, @"pnpm\pnpm.exe") },
            _ => Array.Empty<string>()
        };
        return candidates.Where(File.Exists);
    }

    private static IEnumerable<string> InSubfolders(string root, string relative) =>
        Directory.Exists(root)
            ? Directory.EnumerateDirectories(root).OrderByDescending(directory => directory, StringComparer.OrdinalIgnoreCase)
                .Select(directory => Path.Combine(directory, relative))
            : Array.Empty<string>();

    private static IEnumerable<string> JavaCompilers()
    {
        var home = Environment.GetEnvironmentVariable("JAVA_HOME", EnvironmentVariableTarget.Machine)
            ?? Environment.GetEnvironmentVariable("JAVA_HOME", EnvironmentVariableTarget.User);
        var vendors = new[] { "Eclipse Adoptium", "Java", "Amazon Corretto", "Zulu" }
            .SelectMany(vendor => InSubfolders(Path.Combine(ProgramFiles, vendor), @"bin\javac.exe"));
        var microsoft = Path.Combine(ProgramFiles, "Microsoft");
        var microsoftJdks = Directory.Exists(microsoft)
            ? Directory.EnumerateDirectories(microsoft, "jdk*").Select(directory => Path.Combine(directory, @"bin\javac.exe"))
            : Array.Empty<string>();
        var configured = string.IsNullOrWhiteSpace(home) ? Array.Empty<string>() : new[] { Path.Combine(home, @"bin\javac.exe") };
        return configured.Concat(vendors).Concat(microsoftJdks);
    }

    /// <summary>Versions of desktop apps, read without starting them.</summary>
    public static IReadOnlyList<string> DesktopVersions(string key)
    {
        if (key == SoftwareCatalog.SqlServer)
        {
            return SqlServerVersions();
        }

        var registered = RegistryVersions(key);
        if (registered.Count > 0)
        {
            return registered;
        }

        return key switch
        {
            SoftwareCatalog.Postman => PostmanVersions(),
            SoftwareCatalog.IntelliJ => JetBrainsVersions("IntelliJ IDEA"),
            SoftwareCatalog.PyCharm => JetBrainsVersions("PyCharm"),
            SoftwareCatalog.Rider => JetBrainsVersions("Rider"),
            SoftwareCatalog.WebStorm => JetBrainsVersions("WebStorm"),
            _ => Array.Empty<string>()
        };
    }

    /// <summary>Any SQL Server database engine instance meets the requirement.</summary>
    private static IReadOnlyList<string> SqlServerVersions()
    {
        var versions = new List<string>();
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var server = root.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server");
            using var instances = server?.OpenSubKey(@"Instance Names\SQL");
            foreach (var name in instances?.GetValueNames() ?? Array.Empty<string>())
            {
                if (instances!.GetValue(name) is not string id)
                {
                    continue;
                }

                using var setup = server!.OpenSubKey($@"{id}\Setup");
                if (VersionRules.ExtractVersion(setup?.GetValue("Version") as string) is { } version)
                {
                    versions.Add(version);
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // An unreadable key is treated as no installation.
        }

        return versions.Distinct().ToList();
    }

    private static IReadOnlyList<string> PostmanVersions()
    {
        var root = Path.Combine(LocalAppData, "Postman");
        return !Directory.Exists(root)
            ? Array.Empty<string>()
            : Directory.EnumerateDirectories(root, "app-*")
                .Select(directory => VersionRules.ExtractVersion(Path.GetFileName(directory)))
                .OfType<string>()
                .OrderByDescending(version => Version.TryParse(version, out var parsed) ? parsed : new Version())
                .Take(1)
                .ToList();
    }

    /// <summary>JetBrains Toolbox installs may not appear in Windows' installed apps.</summary>
    private static IReadOnlyList<string> JetBrainsVersions(string product)
    {
        var versions = new List<string>();
        foreach (var info in InSubfolders(Path.Combine(LocalAppData, "Programs"), "product-info.json").Where(File.Exists))
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(info));
                if (json.RootElement.TryGetProperty("name", out var name) && name.GetString()?.Contains(product, StringComparison.OrdinalIgnoreCase) == true
                    && json.RootElement.TryGetProperty("version", out var version) && VersionRules.ExtractVersion(version.GetString()) is { } found)
                {
                    versions.Add(found);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                // An unreadable file only removes this fallback.
            }
        }

        return versions.Distinct().ToList();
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

    /// <summary>JetBrains installers list a build number such as 252.25557, while the product version is in the name.</summary>
    private static string? JetBrainsVersion(string name, string? displayVersion, string pattern)
    {
        if (!Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase))
        {
            return null;
        }

        return new[] { VersionRules.ExtractVersion(name), VersionRules.ExtractVersion(displayVersion) }
            .FirstOrDefault(version => VersionRules.Major(version) >= 2000);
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
            SoftwareCatalog.Java => Embedded(@"^(?:Eclipse Temurin JDK with Hotspot|Java\(TM\) SE Development Kit|Java SE Development Kit|Microsoft Build of OpenJDK)\s+(\d+(?:\.\d+)*)"),
            SoftwareCatalog.Go => Embedded(@"^Go Programming Language \S+ go(\d+(?:\.\d+)+)$"),
            SoftwareCatalog.PostgreSql => Listed(@"^PostgreSQL \d+(\.\d+)?$"),
            SoftwareCatalog.Redis => Listed(@"^Memurai( Developer)?$"),
            SoftwareCatalog.VisualStudio => Listed(@"^Visual Studio (Community|Professional|Enterprise)( \d{4})?$"),
            SoftwareCatalog.IntelliJ => JetBrainsVersion(name, displayVersion, @"^(JetBrains )?IntelliJ IDEA( (Community|Ultimate)( Edition)?)?( \d[\d.]*)?$"),
            SoftwareCatalog.PyCharm => JetBrainsVersion(name, displayVersion, @"^(JetBrains )?PyCharm( (Community|Professional)( Edition)?)?( \d[\d.]*)?$"),
            SoftwareCatalog.Rider => JetBrainsVersion(name, displayVersion, @"^(JetBrains )?Rider( \d[\d.]*)?$"),
            SoftwareCatalog.WebStorm => JetBrainsVersion(name, displayVersion, @"^(JetBrains )?WebStorm( \d[\d.]*)?$"),
            SoftwareCatalog.Postman => Listed(@"^Postman( (x64|x86|arm64))?( \d[\d.]*)?$"),
            SoftwareCatalog.Yarn => Listed(@"^Yarn$"),
            SoftwareCatalog.Pnpm => Listed(@"^pnpm$"),
            _ => null
        };
    }
}
