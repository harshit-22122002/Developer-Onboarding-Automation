using System.Security.Cryptography;
using System.Text;
using DeveloperOnboarding.Agent.Scanning;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>Runs one approved task with a predefined operation, captures its log and verifies the outcome.</summary>
public class AutomationExecutor
{
    private const string LatestDotNetMajor = "10";

    private readonly IScriptRunner _scripts;
    private readonly IVersionDetector _detector;
    private readonly EnvironmentScanner _scanner;
    private readonly AgentOptions _options;
    private readonly ILogger<AutomationExecutor> _logger;
    private readonly IPreflight? _preflight;

    public AutomationExecutor(IScriptRunner scripts, IVersionDetector detector, EnvironmentScanner scanner,
        IOptions<AgentOptions> options, ILogger<AutomationExecutor> logger, IPreflight? preflight = null)
    {
        _scripts = scripts;
        _detector = detector;
        _scanner = scanner;
        _options = options.Value;
        _logger = logger;
        _preflight = preflight;
    }

    public async Task<TaskResultRequest> ExecuteAsync(AgentTask task, CancellationToken cancellationToken)
    {
        var run = new Run();
        _logger.LogInformation("Executing task {TaskId}: {Title}", task.TaskId, task.Title);

        var invalid = TaskValidator.Validate(task);
        if (invalid is not null)
        {
            return run.Failed($"Rejected by the agent: {invalid}");
        }

        if (_options.DryRun && task.ActionType != TaskActions.VerifyEnvironment)
        {
            run.Log($"Dry run: '{task.Title}' was validated but nothing was changed on this computer.");
            return run.Result(TaskStates.Skipped);
        }

        try
        {
            return task.ActionType switch
            {
                TaskActions.InstallSoftware or TaskActions.UpdateSoftware => await InstallAsync(task, InstallInput.From(task), run, cancellationToken),
                TaskActions.CloneRepository => await AfterPreflightAsync(task, run, cancellationToken, () => CloneAsync(task, run, cancellationToken)),
                TaskActions.InstallDependencies => await AfterPreflightAsync(task, run, cancellationToken, () => InstallDependenciesAsync(task, run, cancellationToken)),
                TaskActions.ConfigureSetting => Complete(run, await _scripts.RunAsync(AgentScript.SetSetting,
                    new Dictionary<string, string> { ["Key"] = task.SettingKey! }, cancellationToken)),
                TaskActions.WriteEnvFile => await WriteEnvFileAsync(task, run, cancellationToken),
                TaskActions.SetGitIdentity => Complete(run, await _scripts.RunAsync(AgentScript.SetGitIdentity,
                    new Dictionary<string, string> { ["Name"] = task.GitName!, ["Email"] = task.GitEmail! }, cancellationToken)),
                TaskActions.CreateSshKey => Complete(run, await _scripts.RunAsync(AgentScript.NewSshKey,
                    new Dictionary<string, string> { ["Email"] = task.GitEmail!, ["Folder"] = SshFolder }, cancellationToken)),
                TaskActions.CheckRepositoryAccess => await AfterPreflightAsync(task, run, cancellationToken, () =>
                    CheckRepositoryAccessAsync(task, run, cancellationToken)),
                _ => await VerifyAsync(task.Verify!, run, cancellationToken)
            };
        }
        catch (EnvConflictException ex)
        {
            return run.Failed(ex.Message, EnvConflict.ExitCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Task {TaskId} failed", task.TaskId);
            return run.Failed(DescribeFailure(ex));
        }
    }

    private static string SshFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");

    private static string DescribeFailure(Exception exception) => exception switch
    {
        AgentTaskException => exception.Message,
        UnauthorizedAccessException => $"Access is denied: {exception.Message}",
        IOException => $"A file could not be used: {exception.Message}",
        System.ComponentModel.Win32Exception => $"Windows could not run this step: {exception.Message}",
        _ => $"The Local Agent hit an unexpected {exception.GetType().Name}. Check the agent's log on this computer, then retry."
    };

    private async Task<TaskResultRequest> InstallAsync(AgentTask task, InstallInput input, Run run, CancellationToken cancellationToken)
    {
        var (software, required, rule) = input;

        var before = await _detector.ProbeAsync(software, cancellationToken);
        if (before.Unknown)
        {
            return run.Failed($"Could not check whether {software.Name} is installed. Make sure it runs, then retry.");
        }

        var existing = ChooseVersion(before.Versions, required, rule);
        if (VersionRules.IsSatisfied(existing, required, rule))
        {
            run.Log($"{software.Name} {existing} already satisfies the requirement.");
            return run.Result(TaskStates.Completed, detectedVersion: existing);
        }

        if (await PreflightProblemAsync(task, cancellationToken) is { } problem)
        {
            return run.Failed(problem);
        }

        if (!software.SideBySide && rule == VersionRules.Exact && VersionRules.IsNewer(existing, required))
        {
            return run.Failed($"{software.Name} {existing} is installed and its installer cannot go back to {required}. " +
                $"Uninstall {software.Name} in Windows Settings > Apps, then retry this task.", detectedVersion: existing);
        }

        var process = await _scripts.RunAsync(AgentScript.InstallSoftware, CreateInstallParameters(input), cancellationToken);
        run.Capture(process);

        var detected = ChooseVersion(await _detector.DetectAsync(software, cancellationToken), required, rule);
        if (VersionRules.IsSatisfied(detected, required, rule))
        {
            run.Log($"Verified {software.Name} {detected}.");
            return run.Result(TaskStates.Completed, process.ExitCode, detected);
        }

        if (InstallerFailures.Explain(software.Name, process) is { } reason)
        {
            return run.Failed(reason, process.ExitCode, detected) with { RestartRequired = InstallerFailures.NeedsRestart(process) };
        }

        return run.Failed(
            string.IsNullOrWhiteSpace(process.Error)
                ? $"{software.Name} {required} was not detected after installation (exit code {process.ExitCode})."
                : process.Error,
            process.ExitCode, detected);
    }

    private static Dictionary<string, string> CreateInstallParameters(InstallInput input)
    {
        var (software, required, rule) = input;
        var parameters = new Dictionary<string, string> { ["PackageId"] = ResolvePackageId(software, required, rule) };
        var exactVersion = rule == VersionRules.Exact
            ? string.Join('.', required.Split('.').TakeWhile(part => int.TryParse(part, out _)))
            : string.Empty;
        if (exactVersion.Length > 0)
        {
            parameters["ExactVersion"] = exactVersion;
        }

        return parameters;
    }

    private static string ResolvePackageId(SoftwareDefinition software, string required, string rule)
    {
        var parts = rule == VersionRules.Latest ? Array.Empty<string>() : required.Split('.');
        var major = VersionRules.Major(parts.FirstOrDefault());
        var id = major is not null && software.VersionedWingetId is not null ? software.VersionedWingetId : software.WingetId;

        if (major is not null && software.Available?.Majors is { } majors)
        {
            if (rule == VersionRules.Minimum && !majors.Contains(major.Value))
            {
                // A minimum between two published lines is met by the next newer one.
                major = majors.Where(item => item > major).DefaultIfEmpty(major.Value).Min();
            }

            if (software.PackagesByMajor is { } packages)
            {
                return packages.GetValueOrDefault(major.Value, software.WingetId);
            }

            if (software.Key == SoftwareCatalog.NodeJs && major >= SoftwareCatalog.NodeLtsMajor)
            {
                return software.WingetId;
            }
        }

        if (id.Contains("{minor}"))
        {
            var minor = parts.Length > 1 ? VersionRules.Major(parts[1]) : null;
            if (minor is null)
            {
                return software.WingetId;
            }

            id = id.Replace("{minor}", minor.ToString());
        }

        return id.Replace("{major}", major?.ToString() ?? DefaultMajor(software));
    }

    private static string DefaultMajor(SoftwareDefinition software) =>
        software.Key == SoftwareCatalog.DotNetSdk || software.Available?.Majors is not { Length: > 0 } majors
            ? LatestDotNetMajor
            : majors.Max().ToString();

    private static string? ChooseVersion(IReadOnlyList<string> versions, string required, string rule) =>
        versions.FirstOrDefault(version => VersionRules.IsSatisfied(version, required, rule))
        ?? VersionRules.BestInstalled(versions);

    private async Task<TaskResultRequest> AfterPreflightAsync(AgentTask task, Run run, CancellationToken cancellationToken,
        Func<Task<TaskResultRequest>> work)
    {
        if (await PreflightProblemAsync(task, cancellationToken) is { } problem)
        {
            return run.Failed(problem);
        }

        return await work();
    }

    private Task<string?> PreflightProblemAsync(AgentTask task, CancellationToken cancellationToken) =>
        _preflight is null ? Task.FromResult<string?>(null) : _preflight.CheckAsync(task, cancellationToken);

    private async Task<TaskResultRequest> CheckRepositoryAccessAsync(AgentTask task, Run run, CancellationToken cancellationToken) =>
        Complete(run, await _scripts.RunAsync(AgentScript.TestRepositoryAccess, new Dictionary<string, string>
        {
            ["Url"] = task.RepositoryUrl!, ["Branch"] = task.Branch!, ["SshFolder"] = SshFolder
        }, cancellationToken));

    private async Task<TaskResultRequest> CloneAsync(AgentTask task, Run run, CancellationToken cancellationToken)
    {
        var destination = new Workspace(_options.ResolvedWorkspaceRoot).Resolve(task.ProjectFolder, task.RepositoryFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        run.Log($"Destination: {destination}");
        var (url, branch) = CloneInput.From(task);
        return Complete(run, await _scripts.RunAsync(AgentScript.CloneRepository, new Dictionary<string, string>
        {
            ["Url"] = url,
            ["Branch"] = branch,
            ["Destination"] = destination
        }, cancellationToken));
    }

    private async Task<TaskResultRequest> InstallDependenciesAsync(AgentTask task, Run run, CancellationToken cancellationToken)
    {
        var directory = new Workspace(_options.ResolvedWorkspaceRoot).Resolve(task.ProjectFolder, task.RepositoryFolder);
        if (!Directory.Exists(directory))
        {
            return run.Failed($"Repository folder {directory} does not exist. Clone the repository first.");
        }

        directory = Workspace.ResolveSubfolder(directory, task.WorkingFolder);
        if (!Directory.Exists(directory))
        {
            return run.Failed($"The working folder {task.WorkingFolder} does not exist in this repository. Ask an administrator to check it.");
        }

        return Complete(run, await _scripts.RunAsync(AgentScript.InstallDependencies, new Dictionary<string, string>
        {
            ["Type"] = task.DependencyType!,
            ["Directory"] = directory,
            ["RequiredVersion"] = task.TargetVersion ?? string.Empty,
            ["VersionRule"] = task.VersionRule ?? string.Empty
        }, cancellationToken));
    }

    private async Task<TaskResultRequest> WriteEnvFileAsync(AgentTask task, Run run, CancellationToken cancellationToken)
    {
        var workspace = new Workspace(_options.ResolvedWorkspaceRoot);
        string directory;
        if (task.RepositoryFolder is null)
        {
            directory = workspace.ResolveProject(task.ProjectFolder);
            Directory.CreateDirectory(directory);
        }
        else
        {
            directory = workspace.Resolve(task.ProjectFolder, task.RepositoryFolder);
            if (!Directory.Exists(directory))
            {
                return run.Failed($"Repository folder {directory} does not exist. Clone the repository first.");
            }

            var check = await _scripts.RunAsync(AgentScript.CheckEnvFile, new Dictionary<string, string> { ["Directory"] = directory }, cancellationToken);
            if (check.ExitCode != 0)
            {
                return Complete(run, check);
            }
        }

        var variables = task.EnvironmentVariables!;
        var result = EnvFile.Write(directory, variables, GetManifestPath(directory), task.OverwriteLocalValues);
        if (variables.Count > 0)
        {
            run.Log($"Wrote {string.Join(", ", variables.Select(item => item.Name))} to {result.Path}.");
        }

        if (result.Removed.Count > 0)
        {
            run.Log($"Removed {string.Join(", ", result.Removed)} from {result.Path}.");
        }
        else if (variables.Count == 0)
        {
            run.Log("There were no project variables to remove.");
        }

        return run.Result(TaskStates.Completed, 0);
    }

    /// <summary>Removes every variable this agent wrote to the given folders' .env files.</summary>
    public CleanupResult CleanUp(IEnumerable<CleanupFolder> folders)
    {
        if (_options.DryRun)
        {
            return new CleanupResult(false, 0, "The Local Agent runs in dry-run mode, so nothing was removed.");
        }

        var workspace = new Workspace(_options.ResolvedWorkspaceRoot);
        var removed = 0;
        var failures = new List<string>();
        foreach (var folder in folders)
        {
            try
            {
                var directory = folder.RepositoryFolder is null
                    ? workspace.ResolveProject(folder.ProjectFolder)
                    : workspace.Resolve(folder.ProjectFolder, folder.RepositoryFolder);
                var manifest = GetManifestPath(directory);
                if (Directory.Exists(directory) && File.Exists(manifest))
                {
                    removed += EnvFile.Write(directory, Array.Empty<EnvVariable>(), manifest, overwrite: true,
                        requireReadableManifest: true, removeEditedManaged: true).Removed.Count;
                }
            }
            catch (Exception ex) when (ex is AgentTaskException or IOException or UnauthorizedAccessException)
            {
                failures.Add(ex.Message);
            }
        }

        var note = failures.Count == 0 ? null : string.Join(' ', failures);
        return new CleanupResult(failures.Count == 0, removed, note is { Length: > 400 } ? note[..400] : note);
    }

    private string GetManifestPath(string directory)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory.ToUpperInvariant())));
        return Path.Combine(_options.ResolvedDataDirectory, "env", $"{id}.bin");
    }

    private async Task<TaskResultRequest> VerifyAsync(List<RequiredSoftware> requirements, Run run, CancellationToken cancellationToken)
    {
        var software = requirements.Select(requirement => SoftwareCatalog.FindSoftware(requirement.Key)!).ToList();
        var found = await _scanner.ScanAsync(software, cancellationToken);
        var failures = new List<string>();
        foreach (var requirement in requirements)
        {
            var satisfied = found.Any(item => item.Key == requirement.Key
                && VersionRules.IsSatisfied(item.Version, requirement.RequiredVersion, requirement.VersionRule));
            var installed = string.Join(", ", found.Where(item => item.Key == requirement.Key && item.Version != null).Select(item => item.Version));
            run.Log($"{requirement.Key} {requirement.RequiredVersion} ({requirement.VersionRule}): " +
                $"{(satisfied ? "OK" : "NOT MET")} - installed: {(installed.Length == 0 ? "none" : installed)}");
            if (!satisfied)
            {
                failures.Add($"{requirement.Key} {requirement.RequiredVersion}");
            }
        }

        return failures.Count == 0
            ? run.Result(TaskStates.Completed, verified: found)
            : run.Failed($"Verification failed: {string.Join(", ", failures)} not satisfied.", verified: found);
    }

    private static TaskResultRequest Complete(Run run, ProcessResult process)
    {
        run.Capture(process);
        return process.ExitCode == 0
            ? run.Result(TaskStates.Completed, process.ExitCode)
            : run.Failed(string.IsNullOrWhiteSpace(process.Error) ? $"Exit code {process.ExitCode}." : process.Error, process.ExitCode);
    }

    /// <summary>Log collection for a single task execution.</summary>
    private sealed class Run
    {
        private readonly StringBuilder _output = new();
        private readonly DateTime _startedAt = DateTime.UtcNow;

        public void Log(string line) => _output.AppendLine(line);

        public void Capture(ProcessResult process)
        {
            foreach (var text in new[] { process.Output, process.Error })
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    Log(text);
                }
            }
        }

        public TaskResultRequest Result(string status, int? exitCode = null, string? detectedVersion = null,
            List<ScannedSoftware>? verified = null, string? error = null) =>
            new(status, _output.ToString().Trim(), error, exitCode, detectedVersion, verified, _startedAt,
                // A clock correction during the run must not put the end before the start.
                DateTime.UtcNow < _startedAt ? _startedAt : DateTime.UtcNow);

        public TaskResultRequest Failed(string error, int? exitCode = null, string? detectedVersion = null,
            List<ScannedSoftware>? verified = null) =>
            Result(TaskStates.Failed, exitCode, detectedVersion, verified, error);
    }
}
