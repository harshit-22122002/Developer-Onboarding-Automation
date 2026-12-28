using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Reads the plans and tasks the current user may see.</summary>
public class TaskQueryService
{
    private const int MaxPlans = 100;

    private readonly IRepository<SetupPlan> _plans;
    private readonly IRepository<TaskApproval> _approvals;
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly CurrentUser _currentUser;
    private readonly ProjectChangeService _changes;
    private readonly TaskExpiryService _expiry;

    public TaskQueryService(IRepository<SetupPlan> plans, IRepository<TaskApproval> approvals, IRepository<TaskExecutionLog> logs,
        CurrentUser currentUser, ProjectChangeService changes, TaskExpiryService expiry)
    {
        _plans = plans;
        _approvals = approvals;
        _logs = logs;
        _currentUser = currentUser;
        _changes = changes;
        _expiry = expiry;
    }

    public async Task<List<PlanDto>> GetPlansAsync(bool includeSuperseded)
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        await _expiry.ExpireApprovalsAsync(developerId);
        var plans = await _plans.Query()
            .Where(plan => developerId == null || plan.DeveloperId == developerId)
            .Where(plan => includeSuperseded || plan.Status == SetupPlan.Active)
            .OrderByDescending(plan => plan.CreatedAt)
            .Take(MaxPlans)
            .WithDetails()
            .ToListAsync();

        var result = new List<PlanDto>();
        foreach (var plan in plans)
        {
            var dto = TaskMapper.ToDto(plan);
            if (developerId is not null && plan.Status == SetupPlan.Active)
            {
                dto = dto with { Warnings = await _changes.ConflictsAsync(plan.DeveloperId, plan.ProjectId) };
            }

            result.Add(dto);
        }

        return result;
    }

    public static void EnsureKnownStatus(string? status)
    {
        if (status is not null && !TaskStates.All.Contains(status))
        {
            throw AppException.Invalid("status", "Unknown task status.");
        }
    }

    public async Task<List<TaskDto>> GetTasksAsync(string? status)
    {
        EnsureKnownStatus(status);
        var developerId = await _currentUser.DeveloperScopeAsync();
        await _expiry.FailDisconnectedAsync(developerId);
        await _expiry.ExpireApprovalsAsync(developerId);
        var plans = await _plans.Query()
            .Where(plan => plan.Status == SetupPlan.Active)
            .Where(plan => developerId == null || plan.DeveloperId == developerId)
            .Where(plan => status == null || plan.Tasks.Any(task => task.Status == status))
            .OrderByDescending(plan => plan.CreatedAt)
            .WithDetails()
            .ToListAsync();

        return plans
            .SelectMany(plan => plan.Tasks.OrderBy(task => task.Sequence).Select(task => TaskMapper.ToDto(task, plan)))
            .Where(task => status is null || task.Status == status)
            .ToList();
    }

    public async Task<TaskDetailDto> GetDetailAsync(int taskId)
    {
        var (task, plan) = await LoadAsync(taskId);
        var approvals = await _approvals.Query()
            .Where(approval => approval.TaskId == taskId)
            .OrderByDescending(approval => approval.DecidedAt)
            .ToListAsync();

        return new TaskDetailDto(
            TaskMapper.ToDto(task, plan),
            task.RepositoryUrl,
            approvals.Select(approval => new ApprovalDto(approval.ApprovalId, approval.Decision, approval.DecidedAt, approval.Comment,
                approval.ParametersHash == task.ParametersHash)).ToList(),
            await ReadLogsAsync(taskId));
    }

    public async Task<List<ExecutionLogDto>> GetLogsAsync(int taskId)
    {
        await LoadAsync(taskId);
        return await ReadLogsAsync(taskId);
    }

    public async Task<(OnboardingTask Task, SetupPlan Plan)> LoadAsync(int taskId)
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        var plan = await _plans.Query()
            .Where(item => item.Tasks.Any(task => task.TaskId == taskId))
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .WithDetails()
            .FirstOrDefaultAsync()
            ?? throw AppException.NotFound("Task was not found.");
        return (plan.Tasks.First(task => task.TaskId == taskId), plan);
    }

    private async Task<List<ExecutionLogDto>> ReadLogsAsync(int taskId)
    {
        var logs = await _logs.Query()
            .Where(log => log.TaskId == taskId)
            .OrderByDescending(log => log.LogId)
            .ToListAsync();
        return logs.Select(TaskMapper.ToDto).ToList();
    }
}
