using System.Text.RegularExpressions;

namespace DeveloperOnboarding.Shared;

/// <summary>Validation used on both sides of the wire so a bad value is rejected before it reaches a process.</summary>
public static class InputRules
{
    private static readonly Regex HttpsRepository = new(
        @"^https://[A-Za-z0-9][A-Za-z0-9.-]*(:\d{1,5})?(/[A-Za-z0-9_.~-]+)+/?$", RegexOptions.Compiled);

    private static readonly Regex SshRepository = new(
        @"^git@[A-Za-z0-9][A-Za-z0-9.-]*:[A-Za-z0-9_~][A-Za-z0-9_.~-]*(/[A-Za-z0-9_.~-]+)*$", RegexOptions.Compiled);

    private static readonly Regex BranchName = new(@"^[A-Za-z0-9_][A-Za-z0-9_./-]{0,99}$", RegexOptions.Compiled);

    public const int MaxEnvironmentVariables = 100;
    public const int MaxEnvironmentNameLength = 100;
    public const int MaxEnvironmentValueLength = 2000;

    private static readonly Regex EnvironmentName = new(@"^[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.Compiled);

    public static bool IsValidEnvironmentName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= MaxEnvironmentNameLength && EnvironmentName.IsMatch(name);

    /// <summary>Each value stays on one line of the .env file.</summary>
    public static bool IsValidEnvironmentValue(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxEnvironmentValueLength && !value.Any(char.IsControl);

    public static bool IsValidRepositoryUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.Length <= 500
        && !url.Contains("..", StringComparison.Ordinal)
        && (HttpsRepository.IsMatch(url) || SshRepository.IsMatch(url));

    public static bool IsValidBranch(string? branch) =>
        !string.IsNullOrWhiteSpace(branch)
        && !branch.Contains("..", StringComparison.Ordinal)
        && BranchName.IsMatch(branch);

    /// <summary>Turns a display name into a single safe folder segment.</summary>
    public static string ToFolderName(string? name)
    {
        var cleaned = Regex.Replace(name ?? string.Empty, @"[^A-Za-z0-9_-]+", "-").Trim('-');
        if (cleaned.Length == 0)
        {
            return "project";
        }

        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }
}
