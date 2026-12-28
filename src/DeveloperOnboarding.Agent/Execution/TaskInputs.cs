using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>The fields each action needs from an <see cref="AgentTask"/>.</summary>
public record InstallInput(SoftwareDefinition Software, string Version, string Rule)
{
    public static InstallInput From(AgentTask task) =>
        new(SoftwareCatalog.FindSoftware(task.SoftwareKey)!, task.TargetVersion ?? string.Empty, task.VersionRule!);
}

public record CloneInput(string Url, string Branch)
{
    public static CloneInput From(AgentTask task) => new(task.RepositoryUrl!, task.Branch!);
}
