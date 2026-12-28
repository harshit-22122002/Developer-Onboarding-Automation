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
    private const int MaxTitleLength = 200;
    private const string GitSettingPrefix = "git.";

    public static List<AnalysisItem> Analyze(EnvironmentScan scan, IEnumerable<ProjectRequirement> requirements) =>
        requirements
            .Where(requirement => requirement.Category == ProjectRequirement.SoftwareCategory)
            .OrderBy(requirement => GetInstallOrder(requirement.SoftwareKey))
            .Select(requirement => AnalyzeRequirement(scan, requirement))
            .ToList();

    private static AnalysisItem AnalyzeRequirement(EnvironmentScan scan, ProjectRequirement requirement)
    {
        var scanned = scan.InstalledSoftware.Where(software => software.SoftwareKey == requirement.SoftwareKey).ToList();
        var installed = scanned.Where(software => !string.IsNullOrEmpty(software.Version)).Select(software => software.Version).ToList();
        var matching = installed.FirstOrDefault(version =>
            VersionRules.IsSatisfied(version, requirement.RequiredVersion, requirement.VersionRule));
        var current = matching ?? installed.OrderByDescending(VersionRules.Major).FirstOrDefault();

        var (status, recommendation) =
            matching is not null ? (SoftwareStatuses.Installed, "No action required")
            : scanned.Any(software => software.Status == SoftwareStatuses.Unknown)
                ? (SoftwareStatuses.Unknown, $"Could not check {requirement.SoftwareName}. Scan again")
            : current is null ? (SoftwareStatuses.Missing, $"Install {requirement.SoftwareName}")
            : (SoftwareStatuses.Outdated, $"Update from {current} to {requirement.RequiredVersion}");

        return new AnalysisItem(requirement.SoftwareKey, requirement.SoftwareName, requirement.RequiredVersion,
            requirement.VersionRule, current, status, recommendation);
    }

    /// <summary>The project's requirements plus the tools its repositories and settings need.</summary>
    public static List<ProjectRequirement> EffectiveRequirements(Project project)
    {
        var requirements = project.Requirements.ToList();
        var needed = new List<string>();
        if (project.Repositories.Count > 0 || requirements.Any(requirement => IsGitSetting(requirement.SoftwareKey)))
        {
            needed.Add(SoftwareCatalog.Git);
        }

        needed.AddRange(project.Repositories
            .Where(repository => repository.DependencyType != DependencyTypes.None)
            .Select(repository => GetToolFor(repository.DependencyType)));
        foreach (var key in needed.Distinct().Where(key => requirements.All(requirement => requirement.SoftwareKey != key)).ToList())
        {
            var software = SoftwareCatalog.FindSoftware(key)!;
            requirements.Add(new ProjectRequirement
            {
                ProjectId = project.ProjectId,
                SoftwareKey = key,
                SoftwareName = software.Name,
                RequiredVersion = "Latest approved",
                VersionRule = VersionRules.Latest,
                ApprovedSource = software.ApprovedSource
            });
        }

        return requirements;
    }

    private static bool IsGitSetting(string key) => key.StartsWith(GitSettingPrefix, StringComparison.Ordinal);

    private static string GetToolFor(string dependencyType) =>
        dependencyType == DependencyTypes.Npm ? SoftwareCatalog.NodeJs : SoftwareCatalog.DotNetSdk;

    public static List<OnboardingTask> BuildTasks(EnvironmentScan scan, Project project) =>
        Build(scan, project, project.EnvironmentVariables.Count > 0);

    /// <summary>For a computer that has an earlier .env file after every project variable was removed.</summary>
    public static List<OnboardingTask> BuildTasksWithEnvCleanup(EnvironmentScan scan, Project project) => Build(scan, project, true);

    private static List<OnboardingTask> Build(EnvironmentScan scan, Project project, bool writesEnv)
    {
        var requirements = EffectiveRequirements(project);
        var tasks = CreateSoftwareTasks(scan, project, requirements);
        var gitInstall = string.Join(',', FindSequences(tasks, SoftwareCatalog.Git));
        var gitIsMissing = tasks.Any(task => task.SoftwareKey == SoftwareCatalog.Git && task.ActionType == TaskActions.InstallSoftware);

        foreach (var requirement in requirements.Where(item => item.Category == ProjectRequirement.SettingCategory))
        {
            tasks.Add(CreateSettingTask(requirement, gitIsMissing ? gitInstall : string.Empty));
        }

        foreach (var repository in project.Repositories.OrderBy(item => item.Name))
        {
            AddRepositoryTasks(tasks, project, repository, gitInstall, writesEnv);
        }

        if (project.Repositories.Count == 0 && writesEnv)
        {
            tasks.Add(CreateEnvFileTask(project, project.Name));
        }

        if (tasks.Count > 0 && HasSoftwareRequirement(project))
        {
            tasks.Add(CreateVerificationTask(tasks.Count));
        }

        for (var index = 0; index < tasks.Count; index++)
        {
            tasks[index].Sequence = index + 1;
            tasks[index].AwaitApproval();
            tasks[index].ParametersHash = HashParameters(tasks[index]);
        }

        return tasks;
    }

    private static List<OnboardingTask> CreateSoftwareTasks(EnvironmentScan scan, Project project, List<ProjectRequirement> requirements) =>
        Analyze(scan, requirements)
            .Where(item => item.Status is SoftwareStatuses.Missing or SoftwareStatuses.Outdated)
            .Select(item =>
            {
                var requirement = requirements.First(candidate => candidate.SoftwareKey == item.SoftwareKey);
                return CreateSoftwareTask(item, requirement, !project.Requirements.Contains(requirement));
            })
            .ToList();

    private static OnboardingTask CreateSoftwareTask(AnalysisItem item, ProjectRequirement requirement, bool prerequisite)
    {
        var missing = item.Status == SoftwareStatuses.Missing;
        var action = missing ? TaskActions.InstallSoftware : TaskActions.UpdateSoftware;
        var reason = missing
            ? $"{requirement.SoftwareName} was not found on this computer."
            : $"Installed version {item.InstalledVersion} does not satisfy {requirement.RequiredVersion} ({requirement.VersionRule}).";
        return new OnboardingTask
        {
            IsPrerequisite = prerequisite,
            ActionType = action,
            SoftwareKey = item.SoftwareKey,
            CurrentVersion = item.InstalledVersion,
            TargetVersion = requirement.RequiredVersion,
            VersionRule = requirement.VersionRule,
            Title = SoftwareTitle(action, requirement),
            Description = NeedsUninstallFirst(item)
                ? $"{SoftwareDescription(requirement)} Uninstall {requirement.SoftwareName} {item.InstalledVersion} first: its installer cannot go back to an older version."
                : SoftwareDescription(requirement),
            Reason = prerequisite ? $"{requirement.SoftwareName} is needed to set up this project's repositories or settings." : reason
        };
    }

    private static OnboardingTask CreateSettingTask(ProjectRequirement requirement, string missingGit)
    {
        var setting = SoftwareCatalog.FindSetting(requirement.SoftwareKey)!;
        return new OnboardingTask
        {
            ActionType = TaskActions.ConfigureSetting,
            SettingKey = setting.Key,
            Title = $"Configure {setting.Name}",
            Description = setting.Description,
            Reason = "Required project setting.",
            DependsOn = IsGitSetting(setting.Key) ? missingGit : string.Empty
        };
    }

    private static void AddRepositoryTasks(List<OnboardingTask> tasks, Project project, Repository repository, string gitInstall, bool writesEnv)
    {
        tasks.Add(ForRepository(repository, new OnboardingTask
        {
            ActionType = TaskActions.CloneRepository,
            Title = $"Clone {repository.Name}",
            Description = $"Clone {repository.Url} (branch {repository.Branch}) into the DevOnboarding workspace.",
            Reason = "Assigned project repository.",
            DependsOn = gitInstall
        }));

        var cloneSequence = tasks.Count;
        if (writesEnv)
        {
            var envTask = ForRepository(repository, CreateEnvFileTask(project, repository.Name));
            envTask.DependsOn = cloneSequence.ToString();
            tasks.Add(envTask);
        }

        if (repository.DependencyType != DependencyTypes.None)
        {
            var toolSequences = FindSequences(tasks, GetToolFor(repository.DependencyType));
            tasks.Add(CreateDependencyTask(repository, string.Join(',', toolSequences.Append(cloneSequence))));
        }
    }

    private static OnboardingTask CreateDependencyTask(Repository repository, string dependsOn)
    {
        var npm = repository.DependencyType == DependencyTypes.Npm;
        var hasWorkingFolder = repository.WorkingFolder.Length > 0;
        var where = hasWorkingFolder ? $"the {repository.WorkingFolder} folder of the cloned repository" : "the cloned repository";
        return ForRepository(repository, new OnboardingTask
        {
            ActionType = TaskActions.InstallDependencies,
            WorkingFolder = hasWorkingFolder ? repository.WorkingFolder : null,
            DependencyType = repository.DependencyType,
            Title = npm ? $"Install npm dependencies for {repository.Name}" : $"Restore .NET packages for {repository.Name}",
            Description = npm ? $"Runs npm install in {where}, including its package install scripts." : $"Runs dotnet restore in {where}.",
            Reason = "Project dependencies are required before the application can build.",
            DependsOn = dependsOn
        });
    }

    private static OnboardingTask ForRepository(Repository repository, OnboardingTask task)
    {
        task.RepositoryId = repository.RepositoryId;
        task.RepositoryFolder = InputRules.ToFolderName(repository.Name);
        task.RepositoryUrl = repository.Url;
        task.Branch = repository.Branch;
        return task;
    }

    private static OnboardingTask CreateVerificationTask(int precedingTasks) => new()
    {
        ActionType = TaskActions.VerifyEnvironment,
        Title = "Verify installed versions",
        Description = "Re-checks every required tool on this computer. Read-only.",
        Reason = "Confirms the environment meets the project requirements.",
        DependsOn = string.Join(',', Enumerable.Range(1, precedingTasks))
    };

    /// <summary>Only variable names appear in the task text; values go straight to the agent.</summary>
    private static OnboardingTask CreateEnvFileTask(Project project, string folder)
    {
        var cleanUp = project.EnvironmentVariables.Count == 0;
        var names = string.Join(", ", project.EnvironmentVariables.Select(variable => variable.Name).Order(StringComparer.Ordinal));
        var title = cleanUp ? $"Remove project variables from .env for {folder}" : $"Create .env file for {folder}";
        return new OnboardingTask
        {
            ActionType = TaskActions.WriteEnvFile,
            Title = title.Length > MaxTitleLength ? title[..MaxTitleLength] : title,
            Description = cleanUp
                ? $"Removes the variables this setup wrote to the .env file in the {folder} folder. Your own entries stay."
                : $"Writes {names} to the .env file in the {folder} folder of the DevOnboarding workspace and removes variables the project no longer has.",
            Reason = cleanUp ? "The project no longer has environment variables." : "Required project environment variables.",
            RemoveManagedVariables = cleanUp,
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
        TaskActions.InstallSoftware or TaskActions.UpdateSoftware => MatchesSoftware(task, project),
        TaskActions.WriteEnvFile => MatchesEnvFile(task, project),
        TaskActions.ConfigureSetting => project.Requirements.Any(requirement => requirement.SoftwareKey == task.SettingKey),
        TaskActions.CloneRepository => project.Repositories.Any(repository => IsSameRepository(task, repository)),
        TaskActions.InstallDependencies => project.Repositories.Any(repository => IsSameRepository(task, repository)
            && repository.DependencyType == task.DependencyType && repository.WorkingFolder == (task.WorkingFolder ?? string.Empty)),
        TaskActions.VerifyEnvironment => HasSoftwareRequirement(project),
        _ => true
    };

    private static bool MatchesSoftware(OnboardingTask task, Project project)
    {
        IEnumerable<ProjectRequirement> requirements = task.IsPrerequisite ? EffectiveRequirements(project) : project.Requirements;
        return requirements.Any(requirement => requirement.SoftwareKey == task.SoftwareKey
            && requirement.RequiredVersion == task.TargetVersion && requirement.VersionRule == task.VersionRule);
    }

    private static bool MatchesEnvFile(OnboardingTask task, Project project)
    {
        var hasVariables = project.EnvironmentVariables.Count > 0;
        if (hasVariables == task.RemoveManagedVariables
            || task.EnvironmentVariablesHash != EnvironmentVariableService.Fingerprint(project.EnvironmentVariables))
        {
            return false;
        }

        return task.RepositoryId is null
            ? project.Repositories.Count == 0
            : project.Repositories.Any(repository => IsSameRepository(task, repository));
    }

    private static bool HasSoftwareRequirement(Project project) =>
        project.Requirements.Any(requirement => requirement.Category == ProjectRequirement.SoftwareCategory);

    private static bool IsSameRepository(OnboardingTask task, Repository repository) =>
        repository.RepositoryId == task.RepositoryId && repository.Url == task.RepositoryUrl && repository.Branch == task.Branch
        && (task.RepositoryFolder is null
            || string.Equals(task.RepositoryFolder, InputRules.ToFolderName(repository.Name), StringComparison.OrdinalIgnoreCase));

    /// <summary>Identifies everything in a project that a plan is built from.</summary>
    public static string ProjectFingerprint(Project project) => SecretHasher.Hash(string.Join('\n',
        project.Requirements.OrderBy(item => item.SoftwareKey, StringComparer.Ordinal)
            .Select(item => $"r|{item.Category}|{item.SoftwareKey}|{item.RequiredVersion}|{item.VersionRule}")
            .Concat(project.Repositories.OrderBy(item => item.RepositoryId)
                .Select(item => $"g|{item.RepositoryId}|{item.Name}|{item.Url}|{item.Branch}|{item.DependencyType}|{item.WorkingFolder}"))
            .Append($"e|{EnvironmentVariableService.Fingerprint(project.EnvironmentVariables)}")));

    public static string SoftwareTitle(string action, ProjectRequirement requirement)
    {
        var verb = action == TaskActions.UpdateSoftware ? "Update" : "Install";
        return requirement.VersionRule == VersionRules.Latest
            ? $"{verb} {requirement.SoftwareName}"
            : $"{verb} {requirement.SoftwareName} {requirement.RequiredVersion}";
    }

    public static string SoftwareDescription(ProjectRequirement requirement) =>
        $"Uses the approved source: {requirement.ApprovedSource}. Windows may ask for administrator permission.";

    public static string HashParameters(OnboardingTask task)
    {
        var parameters = string.Join('|', task.ActionType, task.SoftwareKey, task.TargetVersion, task.VersionRule,
            task.RepositoryUrl, task.Branch, task.DependencyType, task.SettingKey);

        // Appended only when present so approvals of existing tasks stay valid.
        if (task.EnvironmentVariablesHash is not null)
        {
            parameters = $"{parameters}|{task.RepositoryId}|{task.EnvironmentVariablesHash}";
        }

        if (task.RepositoryFolder is not null) parameters += $"|f:{task.RepositoryFolder}";
        if (task.WorkingFolder is not null) parameters += $"|w:{task.WorkingFolder}";
        if (task.OverwriteLocalValues) parameters += "|overwrite";
        if (task.RemoveManagedVariables) parameters += "|cleanup";
        return SecretHasher.Hash(parameters);
    }

    private static List<int> FindSequences(List<OnboardingTask> tasks, string softwareKey) =>
        tasks.Select((task, index) => (task, index))
            .Where(pair => pair.task.SoftwareKey == softwareKey)
            .Select(pair => pair.index + 1)
            .ToList();

    private static int GetInstallOrder(string softwareKey) =>
        softwareKey == SoftwareCatalog.Git ? -1 : SoftwareCatalog.Software.ToList().FindIndex(software => software.Key == softwareKey);
}
