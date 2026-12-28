using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services;

/// <summary>
/// Deterministic comparison of a scan with project requirements. This is the only source of
/// executable tasks: the AI may explain them but cannot add actions or change parameters.
/// </summary>
public static class PlanBuilder
{
    public static List<AnalysisItem> Analyze(EnvironmentScan scan, IEnumerable<SoftwareRequirement> requirements)
    {
        var items = new List<AnalysisItem>();
        foreach (var requirement in requirements
            .Where(item => item.Category == SoftwareRequirement.SoftwareCategory)
            .OrderBy(item => InstallOrder(item.SoftwareKey)))
        {
            var installed = scan.InstalledSoftware
                .Where(item => item.SoftwareKey == requirement.SoftwareKey && !string.IsNullOrEmpty(item.Version))
                .Select(item => item.Version)
                .ToList();
            var matching = installed.FirstOrDefault(version =>
                VersionRules.IsSatisfied(version, requirement.RequiredVersion, requirement.VersionRule));
            var current = matching ?? installed.OrderByDescending(VersionRules.Major).FirstOrDefault();

            var (status, recommendation) = matching is not null
                ? (SoftwareStatuses.Installed, "No action required")
                : current is null
                    ? (SoftwareStatuses.Missing, $"Install {requirement.SoftwareName}")
                    : (SoftwareStatuses.Outdated, $"Update from {current} to {requirement.RequiredVersion}");

            items.Add(new AnalysisItem(requirement.SoftwareKey, requirement.SoftwareName, requirement.RequiredVersion,
                requirement.VersionRule, current, status, recommendation));
        }

        return items;
    }

    public static List<OnboardingTask> BuildTasks(EnvironmentScan scan, Project project)
    {
        var tasks = new List<OnboardingTask>();
        var requirements = project.SoftwareRequirements.ToList();

        foreach (var item in Analyze(scan, requirements).Where(item => item.Status != SoftwareStatuses.Installed))
        {
            var requirement = requirements.First(candidate => candidate.SoftwareKey == item.SoftwareKey);
            var action = item.Status == SoftwareStatuses.Missing ? TaskActions.InstallSoftware : TaskActions.UpdateSoftware;
            tasks.Add(new OnboardingTask
            {
                ActionType = action,
                SoftwareKey = item.SoftwareKey,
                CurrentVersion = item.InstalledVersion,
                TargetVersion = requirement.RequiredVersion,
                VersionRule = requirement.VersionRule,
                Title = SoftwareTitle(action, requirement),
                Description = NeedsUninstallFirst(item)
                    ? $"{SoftwareDescription(requirement)} Uninstall {requirement.SoftwareName} {item.InstalledVersion} first: its installer cannot go back to an older version."
                    : SoftwareDescription(requirement),
                Reason = item.Status == SoftwareStatuses.Missing
                    ? $"{requirement.SoftwareName} was not found on this computer."
                    : $"Installed version {item.InstalledVersion} does not satisfy {requirement.RequiredVersion} ({requirement.VersionRule})."
            });
        }

        var gitInstall = SequencesFor(tasks, SoftwareCatalog.Git);
        var gitIsMissing = tasks.Any(task => task.SoftwareKey == SoftwareCatalog.Git && task.ActionType == TaskActions.InstallSoftware);

        foreach (var requirement in requirements.Where(item => item.Category == SoftwareRequirement.SettingCategory))
        {
            var setting = SoftwareCatalog.FindSetting(requirement.SoftwareKey)!;
            tasks.Add(new OnboardingTask
            {
                ActionType = TaskActions.ConfigureSetting,
                SettingKey = setting.Key,
                Title = $"Configure {setting.Name}",
                Description = setting.Description,
                Reason = "Required project setting.",
                DependsOn = gitIsMissing && setting.Key.StartsWith("git.", StringComparison.Ordinal) ? string.Join(',', gitInstall) : string.Empty
            });
        }

        foreach (var repository in project.Repositories.OrderBy(item => item.Name))
        {
            tasks.Add(new OnboardingTask
            {
                ActionType = TaskActions.CloneRepository,
                RepositoryId = repository.RepositoryId,
                RepositoryUrl = repository.Url,
                Branch = repository.Branch,
                Title = $"Clone {repository.Name}",
                Description = $"Clone {repository.Url} (branch {repository.Branch}) into the DevOnboarding workspace.",
                Reason = "Assigned project repository.",
                DependsOn = string.Join(',', gitInstall)
            });

            var cloneSequence = tasks.Count;
            if (project.EnvironmentVariables.Count > 0)
            {
                var envTask = EnvFileTask(project, repository.Name);
                envTask.RepositoryId = repository.RepositoryId;
                envTask.RepositoryUrl = repository.Url;
                envTask.Branch = repository.Branch;
                envTask.DependsOn = cloneSequence.ToString();
                tasks.Add(envTask);
            }

            if (repository.DependencyType == DependencyTypes.None)
            {
                continue;
            }

            var toolKey = repository.DependencyType == DependencyTypes.Npm ? SoftwareCatalog.NodeJs : SoftwareCatalog.DotNetSdk;
            tasks.Add(new OnboardingTask
            {
                ActionType = TaskActions.InstallDependencies,
                RepositoryId = repository.RepositoryId,
                RepositoryUrl = repository.Url,
                Branch = repository.Branch,
                DependencyType = repository.DependencyType,
                Title = repository.DependencyType == DependencyTypes.Npm
                    ? $"Install npm dependencies for {repository.Name}"
                    : $"Restore .NET packages for {repository.Name}",
                Description = repository.DependencyType == DependencyTypes.Npm
                    ? "Runs npm install in the cloned repository, including its package install scripts."
                    : "Runs dotnet restore in the cloned repository.",
                Reason = "Project dependencies are required before the application can build.",
                DependsOn = string.Join(',', SequencesFor(tasks, toolKey).Append(cloneSequence))
            });
        }

        if (project.Repositories.Count == 0 && project.EnvironmentVariables.Count > 0)
        {
            tasks.Add(EnvFileTask(project, project.Name));
        }

        if (tasks.Count > 0 && requirements.Any(item => item.Category == SoftwareRequirement.SoftwareCategory))
        {
            tasks.Add(new OnboardingTask
            {
                ActionType = TaskActions.VerifyEnvironment,
                Title = "Verify installed versions",
                Description = "Re-checks every required tool on this computer. Read-only.",
                Reason = "Confirms the environment meets the project requirements.",
                DependsOn = string.Join(',', Enumerable.Range(1, tasks.Count))
            });
        }

        for (var index = 0; index < tasks.Count; index++)
        {
            tasks[index].Sequence = index + 1;
            tasks[index].Status = TaskStates.AwaitingApproval;
            tasks[index].ParametersHash = HashParameters(tasks[index]);
        }

        return tasks;
    }

    /// <summary>Only variable names appear in the task text; values go straight to the agent.</summary>
    private static OnboardingTask EnvFileTask(Project project, string folder)
    {
        var names = string.Join(", ", project.EnvironmentVariables.Select(item => item.Name).Order(StringComparer.Ordinal));
        var title = $"Create .env file for {folder}";
        return new OnboardingTask
        {
            ActionType = TaskActions.WriteEnvFile,
            Title = title.Length > 200 ? title[..200] : title,
            Description = $"Writes {names} to the .env file in the {folder} folder of the DevOnboarding workspace.",
            Reason = "Required project environment variables.",
            EnvironmentVariablesHash = EnvironmentVariableService.Fingerprint(project.EnvironmentVariables)
        };
    }

    private static bool NeedsUninstallFirst(AnalysisItem item) =>
        SoftwareCatalog.FindSoftware(item.SoftwareKey) is { SideBySide: false }
        && item.VersionRule == VersionRules.Exact
        && VersionRules.IsNewer(item.InstalledVersion, item.RequiredVersion);

    /// <summary>False when the requirement or repository a task was built from has since changed or been removed.</summary>
    public static bool StillMatches(OnboardingTask task, Project project) => task.ActionType switch
    {
        TaskActions.InstallSoftware or TaskActions.UpdateSoftware => project.SoftwareRequirements.Any(item =>
            item.SoftwareKey == task.SoftwareKey && item.RequiredVersion == task.TargetVersion && item.VersionRule == task.VersionRule),
        TaskActions.WriteEnvFile => project.EnvironmentVariables.Count > 0
            && task.EnvironmentVariablesHash == EnvironmentVariableService.Fingerprint(project.EnvironmentVariables)
            && (task.RepositoryId is null
                ? project.Repositories.Count == 0
                : project.Repositories.Any(item =>
                    item.RepositoryId == task.RepositoryId && item.Url == task.RepositoryUrl && item.Branch == task.Branch)),
        TaskActions.ConfigureSetting => project.SoftwareRequirements.Any(item => item.SoftwareKey == task.SettingKey),
        TaskActions.CloneRepository or TaskActions.InstallDependencies => project.Repositories.Any(item =>
            item.RepositoryId == task.RepositoryId && item.Url == task.RepositoryUrl && item.Branch == task.Branch
            && (task.ActionType == TaskActions.CloneRepository || item.DependencyType == task.DependencyType)),
        _ => true
    };

    public static string SoftwareTitle(string action, SoftwareRequirement requirement)
    {
        var verb = action == TaskActions.UpdateSoftware ? "Update" : "Install";
        return requirement.VersionRule == VersionRules.Latest
            ? $"{verb} {requirement.SoftwareName}"
            : $"{verb} {requirement.SoftwareName} {requirement.RequiredVersion}";
    }

    public static string SoftwareDescription(SoftwareRequirement requirement) =>
        $"Uses the approved source: {requirement.ApprovedSource}. Windows may ask for administrator permission.";

    public static string HashParameters(OnboardingTask task)
    {
        var parameters = string.Join('|', task.ActionType, task.SoftwareKey, task.TargetVersion, task.VersionRule,
            task.RepositoryUrl, task.Branch, task.DependencyType, task.SettingKey);

        // Appended only when present so approvals of existing tasks stay valid.
        return SecretHasher.Hash(task.EnvironmentVariablesHash is null
            ? parameters
            : $"{parameters}|{task.RepositoryId}|{task.EnvironmentVariablesHash}");
    }

    private static IEnumerable<int> SequencesFor(List<OnboardingTask> tasks, string softwareKey) =>
        tasks.Select((task, index) => (task, index))
            .Where(pair => pair.task.SoftwareKey == softwareKey)
            .Select(pair => pair.index + 1)
            .ToList();

    private static int InstallOrder(string softwareKey)
    {
        var index = SoftwareCatalog.Software.ToList().FindIndex(item => item.Key == softwareKey);
        return softwareKey == SoftwareCatalog.Git ? -1 : index;
    }
}
