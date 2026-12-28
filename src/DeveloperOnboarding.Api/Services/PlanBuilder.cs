using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services;

public record GitIdentity(string Name, string Email);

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
        var current = matching ?? VersionRules.BestInstalled(installed);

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
            .Select(repository => DependencyTypes.Find(repository.DependencyType))
            .OfType<DependencyManager>()
            .SelectMany(manager => manager.Tools));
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

    public static List<OnboardingTask> BuildTasks(EnvironmentScan scan, Project project, GitIdentity? identity = null) =>
        Build(scan, project, project.EnvironmentVariables.Count > 0, identity);

    /// <summary>For a computer that has an earlier .env file after every project variable was removed.</summary>
    public static List<OnboardingTask> BuildTasksWithEnvCleanup(EnvironmentScan scan, Project project, GitIdentity? identity = null) =>
        Build(scan, project, true, identity);

    private static List<OnboardingTask> Build(EnvironmentScan scan, Project project, bool writesEnv, GitIdentity? identity)
    {
        var requirements = EffectiveRequirements(project);
        var tasks = CreateSoftwareTasks(scan, project, requirements);
        var gitInstall = string.Join(',', FindSequences(tasks, SoftwareCatalog.Git));
        var gitIsMissing = tasks.Any(task => task.SoftwareKey == SoftwareCatalog.Git && task.ActionType == TaskActions.InstallSoftware);

        foreach (var requirement in requirements.Where(item => item.Category == ProjectRequirement.SettingCategory))
        {
            tasks.Add(CreateSettingTask(requirement, gitIsMissing ? gitInstall : string.Empty));
        }

        AddGitSetupTasks(tasks, project, identity, gitIsMissing ? gitInstall : string.Empty);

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

    /// <summary>Identity and SSH key are optional help, so cloning does not wait for them.</summary>
    private static void AddGitSetupTasks(List<OnboardingTask> tasks, Project project, GitIdentity? identity, string missingGit)
    {
        if (identity is null || !NeedsGitIdentity(project))
        {
            return;
        }

        if (InputRules.IsValidGitName(identity.Name) && InputRules.IsValidGitEmail(identity.Email))
        {
            tasks.Add(new OnboardingTask
            {
                ActionType = TaskActions.SetGitIdentity,
                GitName = identity.Name,
                GitEmail = identity.Email,
                Title = "Set Git name and email",
                Description = $"Sets your global Git identity to {identity.Name} <{identity.Email}> if none is set. Existing values stay.",
                Reason = "Commits to private project repositories need an author.",
                DependsOn = missingGit
            });
        }

        if (NeedsSshKey(project) && InputRules.IsValidGitEmail(identity.Email))
        {
            tasks.Add(new OnboardingTask
            {
                ActionType = TaskActions.CreateSshKey,
                GitEmail = identity.Email,
                Title = "Prepare an SSH key",
                Description = "Creates an SSH key in your .ssh folder if you have none and shows its public key, which you add to your Git host. " +
                    "The private key stays on this computer without a passphrase.",
                Reason = "A private repository is cloned over SSH.",
                DependsOn = missingGit
            });
        }
    }

    private static bool NeedsGitIdentity(Project project) => project.Repositories.Any(repository => repository.IsPrivate);

    private static bool NeedsSshKey(Project project) =>
        project.Repositories.Any(repository => repository.IsPrivate && InputRules.IsSshRepository(repository.Url));

    private static void AddRepositoryTasks(List<OnboardingTask> tasks, Project project, Repository repository, string gitInstall, bool writesEnv)
    {
        var cloneDependsOn = gitInstall;
        if (repository.IsPrivate)
        {
            tasks.Add(ForRepository(repository, new OnboardingTask
            {
                ActionType = TaskActions.CheckRepositoryAccess,
                Title = $"Check access to {repository.Name}",
                Description = $"Checks that this computer can read branch {repository.Branch} of {repository.Url}. Nothing is downloaded.",
                Reason = "Finds missing access to a private repository before cloning.",
                DependsOn = gitInstall
            }));
            cloneDependsOn = string.Join(',', new[] { gitInstall, tasks.Count.ToString() }.Where(part => part.Length > 0));
        }

        tasks.Add(ForRepository(repository, new OnboardingTask
        {
            ActionType = TaskActions.CloneRepository,
            Title = $"Clone {repository.Name}",
            Description = $"Clone {repository.Url} (branch {repository.Branch}) into the DevOnboarding workspace.",
            Reason = "Assigned project repository.",
            DependsOn = cloneDependsOn
        }));

        var cloneSequence = tasks.Count;
        if (writesEnv)
        {
            var envTask = ForRepository(repository, CreateEnvFileTask(project, repository.Name));
            envTask.DependsOn = cloneSequence.ToString();
            tasks.Add(envTask);
        }

        if (DependencyTypes.Find(repository.DependencyType) is { } manager)
        {
            var toolSequences = manager.Tools.SelectMany(tool => FindSequences(tasks, tool));
            tasks.Add(CreateDependencyTask(project, repository, manager, string.Join(',', toolSequences.Append(cloneSequence))));
        }
    }

    private static OnboardingTask CreateDependencyTask(Project project, Repository repository, DependencyManager manager, string dependsOn)
    {
        var hasWorkingFolder = repository.WorkingFolder.Length > 0;
        var where = hasWorkingFolder ? $"the {repository.WorkingFolder} folder of the cloned repository" : "the cloned repository";
        var tool = RequiredTool(project, manager);
        return ForRepository(repository, new OnboardingTask
        {
            ActionType = TaskActions.InstallDependencies,
            WorkingFolder = hasWorkingFolder ? repository.WorkingFolder : null,
            DependencyType = repository.DependencyType,
            TargetVersion = tool?.RequiredVersion,
            VersionRule = tool?.VersionRule,
            Title = $"{manager.Title} for {repository.Name}",
            Description = string.Format(manager.Description, where),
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
        TaskActions.CheckRepositoryAccess => project.Repositories.Any(repository => repository.IsPrivate && IsSameRepository(task, repository)),
        TaskActions.SetGitIdentity => NeedsGitIdentity(project),
        TaskActions.CreateSshKey => NeedsSshKey(project),
        TaskActions.InstallDependencies => MatchesDependencies(task, project),
        TaskActions.VerifyEnvironment => HasSoftwareRequirement(project),
        _ => true
    };

    private static bool MatchesSoftware(OnboardingTask task, Project project)
    {
        IEnumerable<ProjectRequirement> requirements = task.IsPrerequisite ? EffectiveRequirements(project) : project.Requirements;
        return requirements.Any(requirement => requirement.SoftwareKey == task.SoftwareKey
            && requirement.RequiredVersion == task.TargetVersion && requirement.VersionRule == task.VersionRule);
    }

    private static bool MatchesDependencies(OnboardingTask task, Project project)
    {
        if (!project.Repositories.Any(repository => IsSameRepository(task, repository)
            && repository.DependencyType == task.DependencyType && repository.WorkingFolder == (task.WorkingFolder ?? string.Empty)))
        {
            return false;
        }

        var tool = DependencyTypes.Find(task.DependencyType) is { } manager ? RequiredTool(project, manager) : null;
        return tool is null
            ? task.TargetVersion is null
            : tool.RequiredVersion == task.TargetVersion && tool.VersionRule == task.VersionRule;
    }

    private static ProjectRequirement? RequiredTool(Project project, DependencyManager manager) =>
        EffectiveRequirements(project).FirstOrDefault(requirement => manager.Tools.Contains(requirement.SoftwareKey));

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
                .Select(item => $"g|{item.RepositoryId}|{item.Name}|{item.Url}|{item.Branch}|{item.DependencyType}|{item.WorkingFolder}|{item.IsPrivate}"))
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
        if (task.GitEmail is not null) parameters += $"|git:{task.GitName}|{task.GitEmail}";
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
