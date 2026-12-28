namespace DeveloperOnboarding.Agent;

public class AgentOptions
{
    public const string Version = "1.0.0";

    public string ServerUrl { get; set; } = "http://localhost:5003";
    public int PollSeconds { get; set; } = 10;

    /// <summary>Must stay well below the two minutes after which the server shows a device as disconnected.</summary>
    public int HeartbeatSeconds { get; set; } = 30;

    public int CommandTimeoutMinutes { get; set; } = 30;

    /// <summary>Free disk space required before installing or downloading. 0 turns the check off.</summary>
    public int MinimumFreeDiskMb { get; set; } = 1024;

    /// <summary>When true, nothing on the computer is changed: approved tasks are reported as Skipped.</summary>
    public bool DryRun { get; set; }

    /// <summary>Folder that repositories are cloned into. Defaults to %USERPROFILE%\DevOnboarding.</summary>
    public string? WorkspaceRoot { get; set; }

    /// <summary>Device credentials and unsent results. Defaults to %LOCALAPPDATA%\DevOnboardingAgent.</summary>
    public string? DataDirectory { get; set; }

    public string ResolvedDataDirectory => !string.IsNullOrWhiteSpace(DataDirectory)
        ? DataDirectory
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevOnboardingAgent");

    public string ResolvedWorkspaceRoot => Path.GetFullPath(!string.IsNullOrWhiteSpace(WorkspaceRoot)
        ? WorkspaceRoot
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "DevOnboarding"));

    /// <summary>Device keys travel in headers, so plain HTTP is only accepted for this computer.</summary>
    public static bool IsSecureServerUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
}
