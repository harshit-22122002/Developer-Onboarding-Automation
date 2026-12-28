using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Plans, task listing, the approval workflow and error analysis.</summary>
public class TaskService
{
    private readonly IRepository<AIPlan> _plans;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<TaskApproval> _approvals;
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly IRepository<Project> _projects;
    private readonly CurrentUser _currentUser;
    private readonly AIService _ai;
    private readonly OnboardingProgressService _progress;
    private readonly AutomationManagementService _automation;
    private readonly ILogger<TaskService> _logger;

    public TaskService(
        IRepository<AIPlan> plans,
        IRepository<OnboardingTask> tasks,
        IRepository<TaskApproval> approvals,
        IRepository<TaskExecutionLog> logs,
        IRepository<Project> projects,
        CurrentUser currentUser,
        AIService ai,
        OnboardingProgressService progress,
        AutomationManagementService automation,
        ILogger<TaskService> logger)
    {
        _plans = plans;
        _tasks = tasks;
        _approvals = approvals;
        _logs = logs;
        _projects = projects;
        _automation = automation;
        _currentUser = currentUser;
        _ai = ai;
        _progress = progress;
        _logger = logger;
    }

    public async Task<List<PlanDto>> GetPlansAsync(bool includeSuperseded)
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        var plans = await _plans.Query()
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .Where(item => includeSuperseded || item.Status == AIPlan.Active)
            .OrderByDescending(item => item.CreatedAt)
            .Take(100)
            .WithDetails()
            .ToListAsync();
        return plans.Select(TaskMapper.ToDto).ToList();
    }

    public async Task<List<TaskDto>> GetTasksAsync(string? status)
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        await _automation.FailDisconnectedAsync(developerId);
        var plans = await _plans.Query()
            .Where(item => item.Status == AIPlan.Active)
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .Where(item => status == null || item.Tasks.Any(task => task.Status == status))
            .OrderByDescending(item => item.CreatedAt)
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
            .Where(item => item.TaskId == taskId)
            .OrderByDescending(item => item.DecidedAt)
            .ToListAsync();

        return new TaskDetailDto(
            TaskMapper.ToDto(task, plan),
            task.RepositoryUrl,
            approvals.Select(item => new ApprovalDto(item.ApprovalId, item.Decision, item.DecidedAt, item.Comment,
                item.ParametersHash == task.ParametersHash)).ToList(),
            await GetLogsAsync(taskId));
    }

    public async Task<List<ExecutionLogDto>> GetLogsAsync(int taskId)
    {
        await LoadAsync(taskId);
        var logs = await _logs.Query()
            .Where(item => item.TaskId == taskId)
            .OrderByDescending(item => item.LogId)
            .ToListAsync();
        return logs.Select(TaskMapper.ToDto).ToList();
    }

    public async Task<TaskDto> DecideAsync(int taskId, string decision, string? comment)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (task, plan) = await LoadAsync(taskId);
        var problem = await ApplyDecisionAsync(task, plan, developerId, decision, comment);
        if (problem is not null)
        {
            throw AppException.Conflict(problem);
        }

        await _tasks.SaveAsync();
        await _progress.RefreshAsync(developerId);
        return TaskMapper.ToDto(task, plan);
    }

    public async Task<BulkDecisionResult> DecideManyAsync(BulkDecisionRequest request)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var updated = 0;
        var skipped = new List<string>();

        foreach (var taskId in request.TaskIds.Distinct())
        {
            var (task, plan) = await LoadAsync(taskId);
            var problem = await ApplyDecisionAsync(task, plan, developerId, request.Decision, request.Comment);
            if (problem is null)
            {
                updated++;
            }
            else
            {
                skipped.Add($"{task.Title}: {problem}");
            }
        }

        await _tasks.SaveAsync();
        await _progress.RefreshAsync(developerId);
        return new BulkDecisionResult(updated, skipped);
    }

    /// <summary>A retry always returns to AwaitingApproval.</summary>
    public async Task<TaskDto> RetryAsync(int taskId)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (task, plan) = await LoadAsync(taskId);

        if (task.Status is not (TaskStates.Failed or TaskStates.Skipped))
        {
            throw AppException.Conflict("Only failed or skipped tasks can be retried.");
        }

        var outdated = await OutdatedReasonAsync(task, plan);
        if (outdated is not null)
        {
            throw AppException.Conflict(outdated);
        }

        task.Status = TaskStates.AwaitingApproval;
        task.StartedAt = null;
        task.CompletedAt = null;
        await _tasks.SaveAsync();
        await _progress.RefreshAsync(developerId);
        return TaskMapper.ToDto(task, plan);
    }

    public async Task<ErrorAnalysisDto> AnalyzeErrorAsync(int taskId)
    {
        var (task, _) = await LoadAsync(taskId);
        var log = await _logs.Query()
            .Where(item => item.TaskId == taskId && item.Result == TaskStates.Failed)
            .OrderByDescending(item => item.LogId)
            .FirstOrDefaultAsync()
            ?? throw AppException.Conflict("This task has no failed execution to analyse.");

        var (advice, source) = await _ai.AnalyzeErrorAsync(task.Title, task.ActionType, log.ExitCode, log.ErrorText ?? string.Empty, log.Output);
        log.AnalysisCause = advice.PossibleCause;
        log.AnalysisSteps = string.Join('\n', advice.Steps);
        log.AnalysisSource = source;
        await _logs.SaveAsync();
        return new ErrorAnalysisDto(taskId, advice.PossibleCause, advice.Steps, source);
    }

    /// <summary>Why a task may no longer be run: its plan, or what the plan was built from, has changed.</summary>
    private async Task<string?> OutdatedReasonAsync(OnboardingTask task, AIPlan plan)
    {
        if (plan.Status != AIPlan.Active || plan.Scan.Device.RevokedAt is not null)
        {
            return "This plan is no longer active. Generate a new plan.";
        }

        var project = await _projects.Query()
            .Include(item => item.Repositories)
            .Include(item => item.SoftwareRequirements)
            .Include(item => item.EnvironmentVariables)
            .Include(item => item.DeveloperProjects)
            .AsSplitQuery()
            .FirstAsync(item => item.ProjectId == plan.ProjectId);
        if (project.IsArchived || !project.DeveloperProjects.Any(link => link.DeveloperId == plan.DeveloperId))
        {
            return "This project is no longer assigned to you.";
        }

        return PlanBuilder.StillMatches(task, project) ? null : "The project changed after this plan was created. Generate a new plan.";
    }

    private async Task<string?> ApplyDecisionAsync(OnboardingTask task, AIPlan plan, int developerId, string decision, string? comment)
    {
        if (plan.DeveloperId != developerId)
        {
            throw AppException.NotFound("Task was not found.");
        }

        if (plan.Status != AIPlan.Active)
        {
            return "This plan was replaced by a newer one.";
        }

        var allowed = decision == TaskApproval.Approve
            ? new[] { TaskStates.AwaitingApproval, TaskStates.Rejected }
            : new[] { TaskStates.AwaitingApproval, TaskStates.Approved };
        if (!allowed.Contains(task.Status))
        {
            return $"A {task.Status} task cannot be {decision.ToLowerInvariant()}.";
        }

        if (decision == TaskApproval.Approve && await OutdatedReasonAsync(task, plan) is { } outdated)
        {
            return outdated;
        }

        task.Status = decision == TaskApproval.Approve ? TaskStates.Approved : TaskStates.Rejected;
        _approvals.Add(new TaskApproval
        {
            TaskId = task.TaskId,
            DeveloperId = developerId,
            Decision = decision,
            ParametersHash = task.ParametersHash,
            Comment = comment?.Trim()
        });
        _logger.LogInformation("Task {TaskId} {Decision} by developer {DeveloperId}", task.TaskId, decision, developerId);
        return null;
    }

    private async Task<(OnboardingTask Task, AIPlan Plan)> LoadAsync(int taskId)
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        var plan = await _plans.Query()
            .Where(item => item.Tasks.Any(task => task.TaskId == taskId))
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .WithDetails()
            .FirstOrDefaultAsync()
            ?? throw AppException.NotFound("Task was not found.");
        return (plan.Tasks.First(item => item.TaskId == taskId), plan);
    }
}
