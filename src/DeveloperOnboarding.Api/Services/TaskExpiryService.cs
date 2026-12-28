using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Closes tasks whose agent went away and resets approvals that waited too long.</summary>
public class TaskExpiryService
{
    private static readonly TimeSpan RunningTimeout = TimeSpan.FromHours(1);
    private static readonly TimeSpan LostTaskGrace = TimeSpan.FromMinutes(2);

    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly OnboardingProgressService _progress;
    private readonly NotificationService _notifications;
    private readonly OnboardingPolicy _policy;

    public TaskExpiryService(IRepository<OnboardingTask> tasks, IRepository<TaskExecutionLog> logs, OnboardingProgressService progress,
        NotificationService notifications, IOptions<OnboardingPolicy> policy)
    {
        _tasks = tasks;
        _logs = logs;
        _progress = progress;
        _notifications = notifications;
        _policy = policy.Value;
    }

    public async Task ExpireApprovalsAsync(int? developerId) => await ExpireAsync(developerId, null);

    public async Task ExpireDeviceApprovalsAsync(int deviceId) => await ExpireAsync(null, deviceId);

    /// <summary>An approval that waited too long goes back to the developer for another review.</summary>
    private async Task ExpireAsync(int? developerId, int? deviceId)
    {
        var cutoff = DateTime.UtcNow - _policy.ApprovalLifetime;
        var expired = await _tasks.Query()
            .Where(task => task.Status == TaskStates.Approved
                && (developerId == null || task.Plan.DeveloperId == developerId)
                && (deviceId == null || task.Plan.Scan.DeviceId == deviceId)
                && !task.Approvals.Any(approval => approval.Decision == TaskApproval.Approved && approval.DecidedAt >= cutoff))
            .ToListAsync();
        if (expired.Count == 0)
        {
            return;
        }

        var note = $"The approval expired after {_policy.ApprovalLifetime.TotalHours:0} hours. Review and approve this task again.";
        expired.ForEach(task => task.AwaitApproval(note));
        await _tasks.SaveAsync();
    }

    /// <summary>A device that went away for good never polls again, so its tasks are failed when tasks are read.</summary>
    public Task FailDisconnectedAsync(int? developerId)
    {
        var startedBefore = DateTime.UtcNow - RunningTimeout;
        var silentSince = DateTime.UtcNow - AgentConnection.HeartbeatTimeout;
        return FailAsync(
            _tasks.Query().Where(task => task.Status == TaskStates.Running && task.StartedAt < startedBefore
                && (developerId == null || task.Plan.DeveloperId == developerId)
                && (task.Plan.Scan.Device.Connection == null || task.Plan.Scan.Device.Connection.LastHeartbeat < silentSince)),
            "The agent went offline and did not report a result.");
    }

    /// <summary>The agent runs one task at a time and only asks for work when idle, so an older Running task was lost.</summary>
    public Task FailLostAsync(int deviceId)
    {
        var lostBefore = DateTime.UtcNow - LostTaskGrace;
        return FailAsync(
            _tasks.Query().Where(task => task.Plan.Scan.DeviceId == deviceId && task.Status == TaskStates.Running && task.StartedAt < lostBefore),
            "The agent restarted or lost the connection before reporting a result. Check the computer, then retry.");
    }

    public Task FailTaskAsync(int taskId, string reason) => FailAsync(_tasks.Query().Where(task => task.TaskId == taskId), reason);

    private async Task FailAsync(IQueryable<OnboardingTask> running, string reason)
    {
        var lost = await running.Include(task => task.Plan).ThenInclude(plan => plan.Scan).ToListAsync();
        if (lost.Count == 0)
        {
            return;
        }

        foreach (var task in lost)
        {
            task.Fail();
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
}
