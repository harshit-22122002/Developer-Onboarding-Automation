using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Hands approved tasks to the owning device exactly once and records the verified result.</summary>
public class AutomationManagementService
{
    private static readonly TimeSpan RunningTimeout = TimeSpan.FromHours(1);
    private static readonly TimeSpan LostTaskGrace = TimeSpan.FromMinutes(2);

    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<AIPlan> _plans;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<SoftwareRequirement> _requirements;
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly IUnitOfWork _unitOfWork;
    private readonly OnboardingProgressService _progress;
    private readonly ILogger<AutomationManagementService> _logger;
    private readonly EnvironmentVariableService _environmentVariables;
    private readonly OnboardingPolicy _policy;
    private readonly NotificationService _notifications;

    public AutomationManagementService(
        IRepository<OnboardingTask> tasks,
        IRepository<AIPlan> plans,
        IRepository<Project> projects,
        IRepository<SoftwareRequirement> requirements,
        IRepository<TaskExecutionLog> logs,
        IUnitOfWork unitOfWork,
        OnboardingProgressService progress,
        ILogger<AutomationManagementService> logger,
        EnvironmentVariableService environmentVariables,
        Microsoft.Extensions.Options.IOptions<OnboardingPolicy> policy,
        NotificationService notifications)
    {
        _notifications = notifications;
        _policy = policy.Value;
        _environmentVariables = environmentVariables;
        _tasks = tasks;
        _plans = plans;
        _projects = projects;
        _requirements = requirements;
        _logs = logs;
        _unitOfWork = unitOfWork;
        _progress = progress;
        _logger = logger;
    }

    public async Task<AgentTask?> ClaimNextAsync(int deviceId)
    {
        // The agent runs one task at a time and only asks for work when idle, so an older Running task was lost.
        var lostBefore = DateTime.UtcNow - LostTaskGrace;
        await FailAsync(
            _tasks.Query().Where(item => item.Plan.Scan.DeviceId == deviceId && item.Status == TaskStates.Running && item.StartedAt < lostBefore),
            "The agent restarted or lost the connection before reporting a result. Check the computer, then retry.");

        if (await _tasks.Query().AnyAsync(item => item.Plan.Scan.DeviceId == deviceId && item.Status == TaskStates.Running))
        {
            return null;
        }

        await ExpireApprovalsAsync(null, deviceId);

        var plans = await _plans.Query()
            .Where(item => item.Scan.DeviceId == deviceId && item.Status == AIPlan.Active
                && !item.Project.IsArchived
                && item.Developer.DeveloperProjects.Any(link => link.ProjectId == item.ProjectId)
                && item.Tasks.Any(task => task.Status == TaskStates.Approved))
            .Include(item => item.Tasks).ThenInclude(item => item.Approvals)
            .OrderBy(item => item.CreatedAt)
            .AsSplitQuery()
            .ToListAsync();

        foreach (var plan in plans)
        {
            var eligible = plan.Tasks
                .Where(task => task.Status == TaskStates.Approved && HasValidApproval(task)
                    && TaskMapper.BlockedReason(task, plan.Tasks) is null)
                .OrderBy(task => task.Sequence);

            foreach (var task in eligible)
            {
                if (!await TryClaimAsync(task.TaskId))
                {
                    continue;
                }

                var agentTask = await ToAgentTaskAsync(task, plan.ProjectId);
                if (agentTask.ActionType == TaskActions.WriteEnvFile && agentTask.EnvironmentVariables is null)
                {
                    await FailAsync(_tasks.Query().Where(item => item.TaskId == task.TaskId),
                        "The project's environment variables changed or could not be read. Ask an administrator to check them, then generate a new plan.");
                    continue;
                }

                if (agentTask.ActionType == TaskActions.VerifyEnvironment && agentTask.Verify is not { Count: > 0 })
                {
                    await FailAsync(_tasks.Query().Where(item => item.TaskId == task.TaskId),
                        "The project no longer has software requirements to verify. Generate a new plan.");
                    continue;
                }

                _logger.LogInformation("Task {TaskId} ({Action}) dispatched to device {DeviceId}", task.TaskId, task.ActionType, deviceId);
                return agentTask;
            }
        }

        return null;
    }

    public async Task SubmitResultAsync(int deviceId, int taskId, TaskResultRequest request)
    {
        var task = await _tasks.Query()
            .Include(item => item.Plan).ThenInclude(item => item.Tasks)
            .FirstOrDefaultAsync(item => item.TaskId == taskId && item.Plan.Scan.DeviceId == deviceId)
            ?? throw AppException.NotFound("Task was not found for this device.");

        if (task.Status != TaskStates.Running)
        {
            throw AppException.Conflict($"Task is {task.Status}; a result was not expected.");
        }

        if (request.StartedAt == default || request.CompletedAt == default)
        {
            throw AppException.Invalid(request.StartedAt == default ? "startedAt" : "completedAt", "The task result needs a start and an end time.");
        }

        var startedAt = request.StartedAt;
        var completedAt = request.CompletedAt;
        if (completedAt.ToUniversalTime() < startedAt.ToUniversalTime())
        {
            // Older agents can send a clock-corrected end time. Keep the result and use the start as the end.
            completedAt = startedAt;
        }

        var status = request.Status;
        var error = request.Error;
        if (status == TaskStates.Completed)
        {
            var verificationError = await VerifyAsync(task, request);
            if (verificationError is not null)
            {
                status = TaskStates.Failed;
                error = verificationError;
            }
        }

        task.Status = status;
        task.CompletedAt = DateTime.UtcNow;
        task.StatusNote = status == TaskStates.Failed && task.ActionType == TaskActions.WriteEnvFile && request.ExitCode == EnvConflict.ExitCode
            ? EnvConflict.Note
            : null;
        if (status == TaskStates.Skipped)
        {
            TaskMapper.SkipDependents(task, task.Plan.Tasks);
        }

        if (status == TaskStates.Completed && task.ActionType is TaskActions.InstallSoftware or TaskActions.UpdateSoftware)
        {
            await RerunVerificationAsync(task);
        }
        _logs.Add(new TaskExecutionLog
        {
            TaskId = taskId,
            DeviceId = deviceId,
            Result = status,
            Output = LogRedactor.Redact(request.Output, 20000),
            ErrorText = string.IsNullOrWhiteSpace(error) ? null : LogRedactor.Redact(error, 4000),
            ExitCode = request.ExitCode,
            StartedAt = startedAt,
            CompletedAt = completedAt
        });
        if (status == TaskStates.Failed)
        {
            await _notifications.TaskFailedAsync(task);
        }

        await _unitOfWork.SaveChangesAsync();
        await _progress.RefreshAsync(task.Plan.DeveloperId);
        _logger.LogInformation("Task {TaskId} finished as {Status} on device {DeviceId}", taskId, status, deviceId);
    }

    /// <summary>A failed verification is run again once a tool it was waiting for has been installed.</summary>
    private async Task RerunVerificationAsync(OnboardingTask finished)
    {
        var verification = await _tasks.Query()
            .Include(item => item.Approvals)
            .FirstOrDefaultAsync(item => item.PlanId == finished.PlanId && item.ActionType == TaskActions.VerifyEnvironment
                && item.Status == TaskStates.Failed);
        if (verification is null || !verification.Dependencies().Contains(finished.Sequence) || !HasValidApproval(verification))
        {
            return;
        }

        var approval = verification.Approvals.OrderByDescending(item => item.ApprovalId).First();
        if (DateTime.UtcNow - approval.DecidedAt > _policy.ApprovalLifetime)
        {
            verification.Status = TaskStates.AwaitingApproval;
            verification.StatusNote = $"\"{finished.Title}\" finished. Approve verification again to re-check the computer.";
        }
        else
        {
            verification.Status = TaskStates.Approved;
            verification.StatusNote = $"Running again because \"{finished.Title}\" finished.";
        }

        verification.StartedAt = null;
        verification.CompletedAt = null;
    }

    /// <summary>An approval that waited too long goes back to the developer for another review.</summary>
    public async Task ExpireApprovalsAsync(int? developerId, int? deviceId = null)
    {
        var cutoff = DateTime.UtcNow - _policy.ApprovalLifetime;
        var expired = await _tasks.Query()
            .Where(item => item.Status == TaskStates.Approved
                && (developerId == null || item.Plan.DeveloperId == developerId)
                && (deviceId == null || item.Plan.Scan.DeviceId == deviceId)
                && !item.Approvals.Any(approval => approval.Decision == TaskApproval.Approve && approval.DecidedAt >= cutoff))
            .ToListAsync();
        if (expired.Count == 0)
        {
            return;
        }

        foreach (var task in expired)
        {
            task.Status = TaskStates.AwaitingApproval;
            task.StatusNote = $"The approval expired after {_policy.ApprovalLifetime.TotalHours:0} hours. Review and approve this task again.";
        }

        await _tasks.SaveAsync();
    }

    /// <summary>Verification service: the reported versions must satisfy the project requirement.</summary>
    private async Task<string?> VerifyAsync(OnboardingTask task, TaskResultRequest request)
    {
        if (task.ActionType is TaskActions.InstallSoftware or TaskActions.UpdateSoftware)
        {
            return VersionRules.IsSatisfied(request.DetectedVersion, task.TargetVersion ?? string.Empty, task.VersionRule ?? VersionRules.Minimum)
                ? null
                : $"Verification failed: expected {task.TargetVersion} ({task.VersionRule}) but detected {request.DetectedVersion ?? "nothing"}.";
        }

        if (task.ActionType != TaskActions.VerifyEnvironment)
        {
            return null;
        }

        var requirements = await SoftwareRequirementsAsync(task.Plan.ProjectId);
        var failures = requirements
            .Where(requirement => !(request.VerifiedSoftware ?? new List<ScannedSoftware>()).Any(item =>
                item?.Key == requirement.SoftwareKey
                && VersionRules.IsSatisfied(VersionRules.ExtractVersion(item.Version), requirement.RequiredVersion, requirement.VersionRule)))
            .Select(requirement => $"{requirement.SoftwareName} {requirement.RequiredVersion}")
            .ToList();
        return failures.Count == 0 ? null : $"Verification failed: {string.Join(", ", failures)} not satisfied.";
    }

    private Task<List<SoftwareRequirement>> SoftwareRequirementsAsync(int projectId) =>
        _requirements.Query()
            .Where(item => item.ProjectId == projectId && item.Category == SoftwareRequirement.SoftwareCategory)
            .ToListAsync();

    /// <summary>The latest decision must be an approval of exactly the current parameters.</summary>
    private static bool HasValidApproval(OnboardingTask task)
    {
        var latest = task.Approvals.OrderByDescending(item => item.ApprovalId).FirstOrDefault();
        return latest is not null
            && latest.Decision == TaskApproval.Approve
            && latest.ParametersHash == task.ParametersHash
            && task.ParametersHash == PlanBuilder.HashParameters(task);
    }

    /// <summary>Conditional update so two concurrent polls can never start the same task.</summary>
    private async Task<bool> TryClaimAsync(int taskId) =>
        await _tasks.Query()
            .Where(item => item.TaskId == taskId && item.Status == TaskStates.Approved)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.Status, TaskStates.Running)
                .SetProperty(item => item.StartedAt, DateTime.UtcNow)) == 1;

    /// <summary>A device that went away for good never polls again, so its tasks are failed when tasks are read.</summary>
    public Task FailDisconnectedAsync(int? developerId)
    {
        var startedBefore = DateTime.UtcNow - RunningTimeout;
        var silentSince = DateTime.UtcNow - AgentConnection.HeartbeatTimeout;
        return FailAsync(
            _tasks.Query().Where(item => item.Status == TaskStates.Running && item.StartedAt < startedBefore
                && (developerId == null || item.Plan.DeveloperId == developerId)
                && (item.Plan.Scan.Device.Connection == null || item.Plan.Scan.Device.Connection.LastHeartbeat < silentSince)),
            "The agent went offline and did not report a result.");
    }

    private async Task FailAsync(IQueryable<OnboardingTask> running, string reason)
    {
        var lost = await running.Include(item => item.Plan).ThenInclude(item => item.Scan).ToListAsync();
        if (lost.Count == 0)
        {
            return;
        }

        foreach (var task in lost)
        {
            task.Status = TaskStates.Failed;
            task.CompletedAt = DateTime.UtcNow;
            _logs.Add(new TaskExecutionLog
            {
                TaskId = task.TaskId,
                DeviceId = task.Plan.Scan.DeviceId,
                Result = TaskStates.Failed,
                ErrorText = reason,
                StartedAt = task.StartedAt ?? DateTime.UtcNow,
                CompletedAt = DateTime.UtcNow
            });
            await _notifications.TaskFailedAsync(task);
        }

        await _tasks.SaveAsync();
        foreach (var developerId in lost.Select(task => task.Plan.DeveloperId).Distinct())
        {
            await _progress.RefreshAsync(developerId);
        }
    }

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
        var verify = task.ActionType == TaskActions.VerifyEnvironment
            ? (await SoftwareRequirementsAsync(projectId))
                .Select(item => new RequiredSoftware(item.SoftwareKey, item.RequiredVersion, item.VersionRule))
                .ToList()
            : null;

        return new AgentTask(task.TaskId, task.ActionType, task.Title, task.SoftwareKey, task.TargetVersion, task.VersionRule,
            task.RepositoryUrl, task.Branch,
            repository is null && !writesEnvFile ? null : ProjectService.FolderOf(project),
            repository is null ? null : task.RepositoryFolder ?? InputRules.ToFolderName(repository.Name),
            task.DependencyType, task.SettingKey, verify, variables,
            task.WorkingFolder, task.OverwriteLocalValues, task.RemoveManagedVariables);
    }
}
