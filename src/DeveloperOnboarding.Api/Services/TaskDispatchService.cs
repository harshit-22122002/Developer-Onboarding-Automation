using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Hands approved tasks to the owning device exactly once.</summary>
public class TaskDispatchService
{
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<SetupPlan> _plans;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<ProjectRequirement> _requirements;
    private readonly EnvironmentVariableService _environmentVariables;
    private readonly TaskExpiryService _expiry;
    private readonly ILogger<TaskDispatchService> _logger;

    public TaskDispatchService(IRepository<OnboardingTask> tasks, IRepository<SetupPlan> plans, IRepository<Project> projects,
        IRepository<ProjectRequirement> requirements, EnvironmentVariableService environmentVariables, TaskExpiryService expiry,
        ILogger<TaskDispatchService> logger)
    {
        _tasks = tasks;
        _plans = plans;
        _projects = projects;
        _requirements = requirements;
        _environmentVariables = environmentVariables;
        _expiry = expiry;
        _logger = logger;
    }

    public async Task<AgentTask?> ClaimNextAsync(int deviceId)
    {
        await _expiry.FailLostAsync(deviceId);
        if (await _tasks.Query().AnyAsync(task => task.Plan.Scan.DeviceId == deviceId && task.Status == TaskStates.Running)
            || await RestartResumeService.Waiting(_tasks.Query(), deviceId).AnyAsync())
        {
            return null;
        }

        await _expiry.ExpireDeviceApprovalsAsync(deviceId);
        foreach (var plan in await LoadReadyPlansAsync(deviceId))
        {
            foreach (var task in FindEligibleTasks(plan))
            {
                if (await ClaimAsync(task, plan.ProjectId) is { } agentTask)
                {
                    _logger.LogInformation("Task {TaskId} ({Action}) dispatched to device {DeviceId}", task.TaskId, task.ActionType, deviceId);
                    return agentTask;
                }
            }
        }

        return null;
    }

    private Task<List<SetupPlan>> LoadReadyPlansAsync(int deviceId) =>
        _plans.Query()
            .Where(plan => plan.Scan.DeviceId == deviceId && plan.Status == SetupPlan.Active
                && !plan.Project.IsArchived
                && plan.Developer.DeveloperProjects.Any(link => link.ProjectId == plan.ProjectId)
                && plan.Tasks.Any(task => task.Status == TaskStates.Approved))
            .Include(plan => plan.Tasks).ThenInclude(task => task.Approvals)
            .OrderBy(plan => plan.CreatedAt)
            .AsSplitQuery()
            .ToListAsync();

    private static IEnumerable<OnboardingTask> FindEligibleTasks(SetupPlan plan) =>
        plan.Tasks
            .Where(task => task.Status == TaskStates.Approved && TaskApprovals.HasValidApproval(task)
                && TaskDependencies.FindBlockedReason(task, plan.Tasks) is null)
            .OrderBy(task => task.Sequence);

    private async Task<AgentTask?> ClaimAsync(OnboardingTask task, int projectId)
    {
        if (!await TryClaimAsync(task.TaskId))
        {
            return null;
        }

        var agentTask = await ToAgentTaskAsync(task, projectId);
        if (FindMissingInput(agentTask) is { } reason)
        {
            await _expiry.FailTaskAsync(task.TaskId, reason);
            return null;
        }

        return agentTask;
    }

    private static string? FindMissingInput(AgentTask task) => task switch
    {
        { ActionType: TaskActions.WriteEnvFile, EnvironmentVariables: null } =>
            "The project's environment variables changed or could not be read. Ask an administrator to check them, then generate a new plan.",
        { ActionType: TaskActions.VerifyEnvironment, Verify: not { Count: > 0 } } =>
            "The project no longer has software requirements to verify. Generate a new plan.",
        _ => null
    };

    /// <summary>Conditional update so two concurrent polls can never start the same task.</summary>
    private async Task<bool> TryClaimAsync(int taskId) =>
        await _tasks.Query()
            .Where(task => task.TaskId == taskId && task.Status == TaskStates.Approved)
            .ExecuteUpdateAsync(update => update
                .SetProperty(task => task.Status, TaskStates.Running)
                .SetProperty(task => task.StartedAt, DateTime.UtcNow)) == 1;

    private async Task<AgentTask> ToAgentTaskAsync(OnboardingTask task, int projectId)
    {
        var writesEnvFile = task.ActionType == TaskActions.WriteEnvFile;
        var query = _projects.Query().Include(item => item.Repositories).AsQueryable();
        if (writesEnvFile)
        {
            query = query.Include(item => item.EnvironmentVariables).AsSplitQuery();
        }

        var project = await query.FirstAsync(item => item.ProjectId == projectId);
        var repository = project.Repositories.FirstOrDefault(item => item.RepositoryId == task.RepositoryId);
        var variables = writesEnvFile && PlanBuilder.StillMatches(task, project)
            ? _environmentVariables.Reveal(project.EnvironmentVariables)
            : null;
        if (variables is { Count: > 0 } && !task.RemoveManagedVariables)
        {
            var names = string.Join('\n', variables.Select(item => item.Name).Order(StringComparer.Ordinal));
            await _tasks.Query().Where(item => item.TaskId == task.TaskId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.DispatchedVariableNames, names));
        }

        var verify = task.ActionType == TaskActions.VerifyEnvironment ? await LoadRequiredSoftwareAsync(projectId) : null;

        return new AgentTask(task.TaskId, task.ActionType, task.Title, task.SoftwareKey, task.TargetVersion, task.VersionRule,
            task.RepositoryUrl, task.Branch,
            repository is null && !writesEnvFile ? null : project.GetWorkspaceFolder(),
            repository is null ? null : task.RepositoryFolder ?? InputRules.ToFolderName(repository.Name),
            task.DependencyType, task.SettingKey, verify, variables,
            task.WorkingFolder, task.OverwriteLocalValues, task.RemoveManagedVariables, task.GitName, task.GitEmail);
    }

    private async Task<List<RequiredSoftware>> LoadRequiredSoftwareAsync(int projectId) =>
        (await _requirements.Query().SoftwareFor(projectId).ToListAsync())
            .Select(requirement => new RequiredSoftware(requirement.SoftwareKey, requirement.RequiredVersion, requirement.VersionRule))
            .ToList();
}
