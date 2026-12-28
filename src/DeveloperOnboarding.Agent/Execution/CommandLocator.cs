namespace DeveloperOnboarding.Agent.Execution;

public static class CommandLocator
{
    private static readonly string[] Extensions = { ".exe", ".cmd", ".bat" };

    /// <summary>Machine and user PATH as stored in Windows now, followed by this process's PATH.</summary>
    public static string SearchPath() => string.Join(';', new[]
        {
            Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine),
            Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User),
            Environment.GetEnvironmentVariable("Path")
        }
        .Where(part => !string.IsNullOrEmpty(part))
        .SelectMany(part => part!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>PATH followed by install folders of tools that PATH does not include.</summary>
    public static string SearchPathWithFallbacks()
    {
        var path = SearchPath();
        var extra = DeveloperOnboarding.Shared.SoftwareCatalog.Software
            .Where(software => software.HasCommand && Find(software.Command) is null)
            .Select(software => DeveloperOnboarding.Agent.Scanning.InstalledApps.KnownExecutables(software.Key).FirstOrDefault())
            .OfType<string>()
            .Select(Path.GetDirectoryName);
        return string.Join(';', extra.Prepend(path));
    }

    public static string? Find(string command)
    {
        foreach (var directory in SearchPath().Split(';'))
        {
            foreach (var extension in Extensions)
            {
                var candidate = Path.Combine(Environment.ExpandEnvironmentVariables(directory.Trim('"')), command + extension);
                if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
