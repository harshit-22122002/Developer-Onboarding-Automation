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

    public AutomationExecutor(IScriptRunner scripts, IVersionDetector detector, EnvironmentScanner scanner,
        IOptions<AgentOptions> options, ILogger<AutomationExecutor> logger)
    {
        _scripts = scripts;
        _detector = detector;
        _scanner = scanner;
        _options = options.Value;
        _logger = logger;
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
                TaskActions.InstallSoftware or TaskActions.UpdateSoftware => await InstallAsync(task, run, cancellationToken),
                TaskActions.CloneRepository => await CloneAsync(task, run, cancellationToken),
                TaskActions.InstallDependencies => await InstallDependenciesAsync(task, run, cancellationToken),
                TaskActions.ConfigureSetting => Complete(run, await _scripts.RunAsync(AgentScript.SetSetting,
                    new Dictionary<string, string> { ["Key"] = task.SettingKey! }, cancellationToken)),
                TaskActions.WriteEnvFile => WriteEnvFile(task, run),
                _ => await VerifyAsync(task, run, cancellationToken)
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Task {TaskId} failed", task.TaskId);
            return run.Failed(ex.Message);
        }
    }

    private async Task<TaskResultRequest> InstallAsync(AgentTask task, Run run, CancellationToken cancellationToken)
    {
        var software = SoftwareCatalog.FindSoftware(task.SoftwareKey)!;
        var required = task.TargetVersion ?? string.Empty;
        var rule = task.VersionRule!;

        var existing = await DetectBestAsync(software, required, rule, cancellationToken);
        if (VersionRules.IsSatisfied(existing, required, rule))
        {
            run.Log($"{software.Name} {existing} already satisfies the requirement.");
            return run.Result(TaskStates.Completed, detectedVersion: existing);
        }

        if (!software.SideBySide && rule == VersionRules.Exact && VersionRules.IsNewer(existing, required))
        {
            return run.Failed($"{software.Name} {existing} is installed and its installer cannot go back to {required}. " +
                $"Uninstall {software.Name} in Windows Settings > Apps, then retry this task.", detectedVersion: existing);
        }

        var parameters = new Dictionary<string, string> { ["PackageId"] = PackageId(software, required, rule) };
        var exactVersion = rule == VersionRules.Exact
            ? string.Join('.', required.Split('.').TakeWhile(part => int.TryParse(part, out _)))
            : string.Empty;
        if (exactVersion.Length > 0)
        {
            parameters["ExactVersion"] = exactVersion;
        }

        var process = await _scripts.RunAsync(AgentScript.InstallSoftware, parameters, cancellationToken);
        run.Capture(process);

        var detected = await DetectBestAsync(software, required, rule, cancellationToken);
        if (VersionRules.IsSatisfied(detected, required, rule))
        {
            run.Log($"Verified {software.Name} {detected}.");
            return run.Result(TaskStates.Completed, process.ExitCode, detected);
        }

        return run.Failed(
            string.IsNullOrWhiteSpace(process.Error)
                ? $"{software.Name} {required} was not detected after installation (exit code {process.ExitCode})."
                : process.Error,
            process.ExitCode, detected);
    }

    private static string PackageId(SoftwareDefinition software, string required, string rule)
    {
        var parts = rule == VersionRules.Latest ? Array.Empty<string>() : required.Split('.');
        var major = VersionRules.Major(parts.FirstOrDefault());
        var id = major is not null && software.VersionedWingetId is not null ? software.VersionedWingetId : software.WingetId;

        if (id.Contains("{minor}"))
        {
            var minor = parts.Length > 1 ? VersionRules.Major(parts[1]) : null;
            if (minor is null)
            {
                return software.WingetId;
            }

            id = id.Replace("{minor}", minor.ToString());
        }

        return id.Replace("{major}", major?.ToString() ?? LatestDotNetMajor);
    }

    private async Task<string?> DetectBestAsync(SoftwareDefinition software, string required, string rule,
        CancellationToken cancellationToken)
    {
        var versions = await _detector.DetectAsync(software, cancellationToken);
        return versions.FirstOrDefault(version => VersionRules.IsSatisfied(version, required, rule))
            ?? versions.OrderByDescending(VersionRules.Major).FirstOrDefault();
    }

    private async Task<TaskResultRequest> CloneAsync(AgentTask task, Run run, CancellationToken cancellationToken)
    {
        var destination = new Workspace(_options.ResolvedWorkspaceRoot).Resolve(task.ProjectFolder, task.RepositoryFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        run.Log($"Destination: {destination}");
        return Complete(run, await _scripts.RunAsync(AgentScript.CloneRepository, new Dictionary<string, string>
        {
            ["Url"] = task.RepositoryUrl!,
            ["Branch"] = task.Branch!,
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

        return Complete(run, await _scripts.RunAsync(AgentScript.InstallDependencies, new Dictionary<string, string>
        {
            ["Type"] = task.DependencyType!,
            ["Directory"] = directory
        }, cancellationToken));
    }

    private TaskResultRequest WriteEnvFile(AgentTask task, Run run)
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
        }

        var variables = task.EnvironmentVariables!;
        var path = EnvFile.Write(directory, variables);
        run.Log($"Wrote {string.Join(", ", variables.Select(item => item.Name))} to {path}.");
        return run.Result(TaskStates.Completed, 0);
    }

    private async Task<TaskResultRequest> VerifyAsync(AgentTask task, Run run, CancellationToken cancellationToken)
    {
        var software = task.Verify!.Select(item => SoftwareCatalog.FindSoftware(item.Key)!).ToList();
        var found = await _scanner.ScanAsync(software, cancellationToken);
        var failures = new List<string>();
        foreach (var requirement in task.Verify!)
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
            new(status, _output.ToString().Trim(), error, exitCode, detectedVersion, verified, _startedAt, DateTime.UtcNow);

        public TaskResultRequest Failed(string error, int? exitCode = null, string? detectedVersion = null,
            List<ScannedSoftware>? verified = null) =>
            Result(TaskStates.Failed, exitCode, detectedVersion, verified, error);
    }
}
