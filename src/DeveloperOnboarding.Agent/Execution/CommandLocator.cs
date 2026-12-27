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
