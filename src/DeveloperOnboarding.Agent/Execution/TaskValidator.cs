using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>The agent re-checks every task itself and does not rely on the server having validated it.</summary>
public static class TaskValidator
{
    public static string? Validate(AgentTask task) => task.ActionType switch
    {
        TaskActions.InstallSoftware or TaskActions.UpdateSoftware =>
            SoftwareCatalog.FindSoftware(task.SoftwareKey) is null
                ? $"Software '{task.SoftwareKey}' is not on the approved list."
                : VersionRules.IsValidRequirement(task.TargetVersion, task.VersionRule)
                    ? null
                    : "Invalid version requirement.",
        TaskActions.CloneRepository =>
            !InputRules.IsValidRepositoryUrl(task.RepositoryUrl) ? "Invalid repository URL."
            : !InputRules.IsValidBranch(task.Branch) ? "Invalid branch name."
            : ValidateFolders(task),
        TaskActions.InstallDependencies =>
            task.DependencyType is DependencyTypes.Npm or DependencyTypes.DotNet
                ? ValidateFolders(task)
                : "Unsupported dependency type.",
        TaskActions.ConfigureSetting =>
            SoftwareCatalog.FindSetting(task.SettingKey) is null ? $"Setting '{task.SettingKey}' is not on the approved list." : null,
        TaskActions.VerifyEnvironment =>
            task.Verify is { Count: > 0 } && task.Verify.All(item => SoftwareCatalog.FindSoftware(item.Key) is not null)
                ? null
                : "Invalid verification list.",
        _ => $"Action '{task.ActionType}' is not supported."
    };

    private static string? ValidateFolders(AgentTask task) =>
        Workspace.IsValidFolderName(task.ProjectFolder) && Workspace.IsValidFolderName(task.RepositoryFolder)
            ? null
            : "Invalid project or repository folder name.";
}
