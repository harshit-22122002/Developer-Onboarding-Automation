using System.Net.NetworkInformation;
using System.Net.Sockets;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Execution;

public interface IPreflight
{
    /// <summary>Why the task cannot succeed on this computer right now, or null.</summary>
    Task<string?> CheckAsync(AgentTask task, CancellationToken cancellationToken);
}

/// <summary>Checks disk space and connectivity before work that downloads files.</summary>
public class Preflight : IPreflight
{
    private readonly AgentOptions _options;

    public Preflight(IOptions<AgentOptions> options)
    {
        _options = options.Value;
    }

    public async Task<string?> CheckAsync(AgentTask task, CancellationToken cancellationToken)
    {
        if (NeedsDisk(task) && DiskProblem(task) is { } disk)
        {
            return disk;
        }

        return NeedsNetwork(task) ? await NetworkProblemAsync(task, cancellationToken) : null;
    }

    private static bool NeedsDisk(AgentTask task) => task.ActionType is
        TaskActions.InstallSoftware or TaskActions.UpdateSoftware or TaskActions.CloneRepository or TaskActions.InstallDependencies;

    private static bool NeedsNetwork(AgentTask task) => task.ActionType is
        TaskActions.InstallSoftware or TaskActions.UpdateSoftware or TaskActions.CloneRepository
        or TaskActions.InstallDependencies or TaskActions.CheckRepositoryAccess;

    private string? DiskProblem(AgentTask task)
    {
        var neededMb = task.ActionType is TaskActions.InstallSoftware or TaskActions.UpdateSoftware
            ? InstallSpace(task.SoftwareKey)
            : _options.MinimumFreeDiskMb;
        if (neededMb <= 0)
        {
            return null;
        }

        var folder = task.ActionType is TaskActions.InstallSoftware or TaskActions.UpdateSoftware
            ? Environment.SystemDirectory
            : _options.ResolvedWorkspaceRoot;
        var drive = new DriveInfo(Path.GetPathRoot(folder)!);
        var freeMb = drive.AvailableFreeSpace / (1024 * 1024);
        return freeMb < neededMb
            ? $"Not enough disk space on {drive.Name}: {freeMb} MB free and {neededMb} MB needed. Free up disk space, then retry."
            : null;
    }

    private async Task<string?> NetworkProblemAsync(AgentTask task, CancellationToken cancellationToken)
    {
        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            return "This computer has no network connection. Connect to the internet, then retry.";
        }

        var (host, port) = Target(task);
        if (host is null || HasProxy(host))
        {
            return null;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token);
            return null;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return $"Could not reach {host}. Check the network connection, VPN or proxy, then retry.";
        }
    }

    private int InstallSpace(string? softwareKey) =>
        SoftwareCatalog.FindSoftware(softwareKey) is { InstallSpaceMb: > 0 } software
            ? software.InstallSpaceMb
            : _options.MinimumFreeDiskMb;

    private static (string? Host, int Port) Target(AgentTask task)
    {
        switch (task.ActionType)
        {
            case TaskActions.CloneRepository or TaskActions.CheckRepositoryAccess when task.RepositoryUrl is { } url:
                if (url.StartsWith("git@", StringComparison.Ordinal))
                {
                    var sshConfig = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
                    return File.Exists(sshConfig) ? (null, 0) : (url[4..url.IndexOf(':')], 22);
                }

                return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? (uri.Host, uri.Port) : (null, 0);
            case TaskActions.InstallDependencies:
                // Projects often use private package feeds, so only a working network is required here.
                return (null, 0);
            default:
                return ("cdn.winget.microsoft.com", 443);
        }
    }

    /// <summary>Behind a proxy a direct connection may be blocked even though downloads work.</summary>
    private static bool HasProxy(string host)
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HTTPS_PROXY")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("https_proxy")))
        {
            return true;
        }

        var target = new Uri($"https://{host}");
        var proxy = HttpClient.DefaultProxy;
        return !proxy.IsBypassed(target) && proxy.GetProxy(target) is { } via && via != target;
    }
}
