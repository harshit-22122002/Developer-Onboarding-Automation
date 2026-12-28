using System.Text.RegularExpressions;

namespace DeveloperOnboarding.Shared;

/// <summary>Validation used on both sides of the wire so a bad value is rejected before it reaches a process.</summary>
public static class InputRules
{
    private static readonly Regex HttpsRepository = new(
        @"^https://[A-Za-z0-9][A-Za-z0-9.-]*(:\d{1,5})?(/[A-Za-z0-9_.~-]+)+/?\z", RegexOptions.Compiled);

    private static readonly Regex SshRepository = new(
        @"^git@[A-Za-z0-9][A-Za-z0-9.-]*:[A-Za-z0-9_~][A-Za-z0-9_.~-]*(/[A-Za-z0-9_.~-]+)*\z", RegexOptions.Compiled);

    private static readonly Regex BranchName = new(@"^[A-Za-z0-9_][A-Za-z0-9_./-]{0,99}\z", RegexOptions.Compiled);

    private static readonly Regex SubfolderSegment = new(@"^[A-Za-z0-9_][A-Za-z0-9_.-]{0,59}\z", RegexOptions.Compiled);

    private static readonly Regex ReservedWindowsName = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public const int MaxFolderNameLength = 60;
    public const int MaxEnvironmentVariables = 100;
    public const int MaxEnvironmentNameLength = 100;
    public const int MaxEnvironmentValueLength = 2000;
    public const int MaxSubfolderLength = 200;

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

    public static bool IsSshRepository(string? url) => url?.StartsWith("git@", StringComparison.Ordinal) == true;

    /// <summary>A Git author name that cannot be read as a command-line option.</summary>
    public static bool IsValidGitName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 150 && !name.TrimStart().StartsWith('-')
        && !name.Any(char.IsControl) && !name.Contains('"');

    public static bool IsValidGitEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 256 && !email.StartsWith('-') && email.IndexOf('@') > 0
        && !email.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) || character == '"');

    /// <summary>Identifies a repository regardless of a trailing slash, a ".git" suffix or the transport used.</summary>
    public static string RepositoryIdentity(string url)
    {
        var value = url.Trim();
        if (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            value = value["https://".Length..];
        }
        else if (value.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            value = value["git@".Length..];
            var colon = value.IndexOf(':');
            if (colon >= 0)
            {
                value = $"{value[..colon]}/{value[(colon + 1)..]}";
            }
        }

        value = value.TrimEnd('/');
        if (value.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^4];
        }

        var slash = value.IndexOf('/');
        if (slash < 0)
        {
            return value.ToLowerInvariant();
        }

        var host = value[..slash].ToLowerInvariant();
        return host is "github.com" or "gitlab.com" or "bitbucket.org" ? value.ToLowerInvariant() : host + value[slash..];
    }

    public static bool IsValidBranch(string? branch) =>
        !string.IsNullOrWhiteSpace(branch)
        && !branch.Contains("..", StringComparison.Ordinal)
        && !branch.Contains("//", StringComparison.Ordinal)
        && !branch.EndsWith('/')
        && !branch.EndsWith('.')
        && !branch.EndsWith(".lock", StringComparison.Ordinal)
        && BranchName.IsMatch(branch);

    /// <summary>A relative folder inside a repository, such as "src/web". Empty means the repository root.</summary>
    public static bool IsValidSubfolder(string? subfolder)
    {
        if (string.IsNullOrEmpty(subfolder))
        {
            return true;
        }

        return subfolder.Length <= MaxSubfolderLength
            && subfolder.Split('/').All(segment => SubfolderSegment.IsMatch(segment)
                && !segment.EndsWith('.')
                && !IsReservedWindowsName(segment.Split('.')[0]));
    }

    public static string NormalizeSubfolder(string? subfolder) =>
        (subfolder ?? string.Empty).Trim().Replace('\\', '/').Trim('/');

    public static bool IsReservedWindowsName(string name) => ReservedWindowsName.IsMatch(name);

    /// <summary>Turns a display name into a single safe folder segment.</summary>
    public static string ToFolderName(string? name)
    {
        var cleaned = Regex.Replace(name ?? string.Empty, @"[^A-Za-z0-9_-]+", "-").Trim('-');
        if (cleaned.Length == 0)
        {
            return "project";
        }

        if (IsReservedWindowsName(cleaned))
        {
            return $"{cleaned}-folder";
        }

        return cleaned.Length > MaxFolderNameLength ? cleaned[..MaxFolderNameLength] : cleaned;
    }

    /// <summary>Appends a suffix while staying within the folder name limit.</summary>
    public static string WithFolderSuffix(string folder, string suffix)
    {
        var room = MaxFolderNameLength - suffix.Length - 1;
        return $"{(folder.Length > room ? folder[..room] : folder)}-{suffix}";
    }
}
