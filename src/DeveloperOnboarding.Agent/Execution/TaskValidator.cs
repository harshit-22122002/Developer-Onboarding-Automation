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
            DependencyTypes.Find(task.DependencyType) is null ? "Unsupported dependency type."
            : !InputRules.IsValidSubfolder(task.WorkingFolder) ? "Invalid working folder."
            : ValidateFolders(task),
        TaskActions.ConfigureSetting =>
            SoftwareCatalog.FindSetting(task.SettingKey) is null ? $"Setting '{task.SettingKey}' is not on the approved list." : null,
        TaskActions.WriteEnvFile => ValidateEnvFile(task),
        TaskActions.SetGitIdentity =>
            InputRules.IsValidGitName(task.GitName) && InputRules.IsValidGitEmail(task.GitEmail) ? null : "Invalid Git name or email.",
        TaskActions.CreateSshKey => InputRules.IsValidGitEmail(task.GitEmail) ? null : "Invalid email for the SSH key.",
        TaskActions.CheckRepositoryAccess =>
            !InputRules.IsValidRepositoryUrl(task.RepositoryUrl) ? "Invalid repository URL."
            : !InputRules.IsValidBranch(task.Branch) ? "Invalid branch name."
            : null,
        TaskActions.VerifyEnvironment =>
            task.Verify is { Count: > 0 } && task.Verify.All(item => SoftwareCatalog.FindSoftware(item.Key) is not null)
                ? null
                : "Invalid verification list.",
        _ => $"Action '{task.ActionType}' is not supported."
    };

    private static string? ValidateEnvFile(AgentTask task)
    {
        if (!Workspace.IsValidFolderName(task.ProjectFolder)
            || (task.RepositoryFolder is not null && !Workspace.IsValidFolderName(task.RepositoryFolder))
            || (task.RepositoryFolder is null && task.RepositoryUrl is not null))
        {
            return "Invalid project or repository folder name.";
        }

        var variables = task.EnvironmentVariables;
        var countIsValid = variables is not null && (task.RemoveManagedVariables
            ? variables.Count == 0
            : variables.Count is > 0 and <= InputRules.MaxEnvironmentVariables);
        if (!countIsValid)
        {
            return "Invalid list of environment variables.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var variable in variables!)
        {
            if (variable is null || !InputRules.IsValidEnvironmentName(variable.Name))
            {
                return "Invalid environment variable name.";
            }

            if (!InputRules.IsValidEnvironmentValue(variable.Value) || !names.Add(variable.Name))
            {
                return $"Invalid or duplicate environment variable {variable.Name}.";
            }
        }

        return null;
    }

    private static string? ValidateFolders(AgentTask task) =>
        Workspace.IsValidFolderName(task.ProjectFolder) && Workspace.IsValidFolderName(task.RepositoryFolder)
            ? null
            : "Invalid project or repository folder name.";
}
