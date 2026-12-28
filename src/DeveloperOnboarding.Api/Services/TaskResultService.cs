using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Verifies and records the result the Local Agent reports for a task.</summary>
public class TaskResultService
{
    private const int MaxOutputLength = 20000;
    private const int MaxErrorLength = 4000;

    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<ProjectRequirement> _requirements;
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly OnboardingProgressService _progress;
    private readonly NotificationService _notifications;
    private readonly IUnitOfWork _unitOfWork;
    private readonly OnboardingPolicy _policy;
    private readonly ILogger<TaskResultService> _logger;

    public TaskResultService(IRepository<OnboardingTask> tasks, IRepository<ProjectRequirement> requirements,
        IRepository<TaskExecutionLog> logs, OnboardingProgressService progress, NotificationService notifications,
        IUnitOfWork unitOfWork, IOptions<OnboardingPolicy> policy, ILogger<TaskResultService> logger)
    {
        _tasks = tasks;
        _requirements = requirements;
        _logs = logs;
        _progress = progress;
        _notifications = notifications;
        _unitOfWork = unitOfWork;
        _policy = policy.Value;
        _logger = logger;
    }

    public async Task SubmitResultAsync(int deviceId, int taskId, TaskResultRequest request)
    {
        var task = await LoadRunningTaskAsync(deviceId, taskId);
        var (startedAt, completedAt) = CorrectTimes(request);
        var (status, error) = await VerifyOutcomeAsync(task, request);

        var envConflict = status == TaskStates.Failed && task.ActionType == TaskActions.WriteEnvFile && request.ExitCode == EnvConflict.ExitCode;
        var waitsForRestart = status == TaskStates.Failed && request.RestartRequired && task.CanWaitForRestart();
        if (waitsForRestart)
        {
            task.WaitForRestart(request.CompletedAt.ToUniversalTime());
        }
        else
        {
            task.Finish(status, envConflict ? EnvConflict.Note : null);
        }

        if (status == TaskStates.Completed && task.InstallsSoftware())
        {
            await RerunVerificationAsync(task);
        }

        _logs.Add(CreateLog(deviceId, taskId, request, status, error, startedAt, completedAt));
        if (status == TaskStates.Failed && !waitsForRestart)
        {
            await _notifications.TaskFailedAsync(task);
        }

        await _unitOfWork.SaveChangesAsync();
        await _progress.RefreshAsync(task.Plan.DeveloperId);
        _logger.LogInformation("Task {TaskId} finished as {Status} on device {DeviceId}", taskId, status, deviceId);
    }

    private async Task<OnboardingTask> LoadRunningTaskAsync(int deviceId, int taskId)
    {
        var task = await _tasks.Query()
            .Include(item => item.Plan)
            .FirstOrDefaultAsync(item => item.TaskId == taskId && item.Plan.Scan.DeviceId == deviceId)
            ?? throw AppException.NotFound("Task was not found for this device.");
        if (task.Status != TaskStates.Running)
        {
            throw AppException.Conflict($"Task is {task.Status}; a result was not expected.");
        }

        return task;
    }

    private static (DateTime StartedAt, DateTime CompletedAt) CorrectTimes(TaskResultRequest request)
    {
        if (request.StartedAt == default || request.CompletedAt == default)
        {
            throw AppException.Invalid(request.StartedAt == default ? "startedAt" : "completedAt", "The task result needs a start and an end time.");
        }

        var completedAt = request.CompletedAt.ToUniversalTime() < request.StartedAt.ToUniversalTime()
            ? request.StartedAt
            : request.CompletedAt;
        return (request.StartedAt, completedAt);
    }

    private async Task<(string Status, string? Error)> VerifyOutcomeAsync(OnboardingTask task, TaskResultRequest request)
    {
        if (request.Status != TaskStates.Completed)
        {
            return (request.Status, request.Error);
        }

        var failure = await FindVerificationFailureAsync(task, request);
        return failure is null ? (request.Status, request.Error) : (TaskStates.Failed, failure);
    }

    /// <summary>The reported versions must satisfy the project requirement.</summary>
    private async Task<string?> FindVerificationFailureAsync(OnboardingTask task, TaskResultRequest request)
    {
        if (task.InstallsSoftware())
        {
            return VersionRules.IsSatisfied(request.DetectedVersion, task.TargetVersion ?? string.Empty, task.VersionRule ?? VersionRules.Minimum)
                ? null
                : $"Verification failed: expected {task.TargetVersion} ({task.VersionRule}) but detected {request.DetectedVersion ?? "nothing"}.";
        }

        if (task.ActionType != TaskActions.VerifyEnvironment)
        {
            return null;
        }

        var verified = request.VerifiedSoftware ?? new List<ScannedSoftware>();
        var requirements = await _requirements.Query().SoftwareFor(task.Plan.ProjectId).ToListAsync();
        var failures = requirements
            .Where(requirement => !verified.Any(software => software?.Key == requirement.SoftwareKey
                && VersionRules.IsSatisfied(VersionRules.ExtractVersion(software.Version), requirement.RequiredVersion, requirement.VersionRule)))
            .Select(requirement => $"{requirement.SoftwareName} {requirement.RequiredVersion}")
            .ToList();
        return failures.Count == 0 ? null : $"Verification failed: {string.Join(", ", failures)} not satisfied.";
    }

    private static TaskExecutionLog CreateLog(int deviceId, int taskId, TaskResultRequest request, string status, string? error,
        DateTime startedAt, DateTime completedAt) => new()
    {
        TaskId = taskId,
        DeviceId = deviceId,
        Result = status,
        Output = LogRedactor.Redact(request.Output, MaxOutputLength),
        ErrorText = string.IsNullOrWhiteSpace(error) ? null : LogRedactor.Redact(error, MaxErrorLength),
        ExitCode = request.ExitCode,
        StartedAt = startedAt,
        CompletedAt = completedAt
    };

    /// <summary>A failed verification is run again once a tool it was waiting for has been installed.</summary>
    private async Task RerunVerificationAsync(OnboardingTask finished)
    {
        var verification = await _tasks.Query()
            .Include(task => task.Approvals)
            .FirstOrDefaultAsync(task => task.PlanId == finished.PlanId && task.ActionType == TaskActions.VerifyEnvironment
                && task.Status == TaskStates.Failed);
        if (verification is null || !verification.Dependencies().Contains(finished.Sequence) || !TaskApprovals.HasValidApproval(verification))
        {
            return;
        }

        var approval = TaskApprovals.FindLatest(verification)!;
        if (DateTime.UtcNow - approval.DecidedAt > _policy.ApprovalLifetime)
        {
            verification.Retry($"\"{finished.Title}\" finished. Approve verification again to re-check the computer.");
        }
        else
        {
            verification.QueueAgain($"Running again because \"{finished.Title}\" finished.");
        }
    }
}
