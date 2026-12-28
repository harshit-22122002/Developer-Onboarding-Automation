using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Lets developers approve, reject and retry their own tasks.</summary>
public class TaskApprovalService
{
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<TaskApproval> _approvals;
    private readonly IRepository<Project> _projects;
    private readonly TaskQueryService _queries;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingProgressService _progress;
    private readonly ILogger<TaskApprovalService> _logger;

    public TaskApprovalService(IRepository<OnboardingTask> tasks, IRepository<TaskApproval> approvals, IRepository<Project> projects,
        TaskQueryService queries, CurrentUser currentUser, OnboardingProgressService progress, ILogger<TaskApprovalService> logger)
    {
        _tasks = tasks;
        _approvals = approvals;
        _projects = projects;
        _queries = queries;
        _currentUser = currentUser;
        _progress = progress;
        _logger = logger;
    }

    public async Task<TaskDto> DecideAsync(int taskId, string decision, string? comment)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (task, plan) = await _queries.LoadAsync(taskId);
        await ApplyDecisionAsync(task, plan, developerId, decision, comment);
        await SaveAsync(developerId);
        return TaskMapper.ToDto(task, plan);
    }

    public async Task<BulkDecisionResult> DecideManyAsync(BulkDecisionRequest request)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var updated = 0;
        var skipped = new List<string>();

        var selected = new List<(OnboardingTask Task, SetupPlan Plan)>();
        foreach (var taskId in request.TaskIds.Distinct())
        {
            selected.Add(await _queries.LoadAsync(taskId));
        }

        // Prerequisites are decided first, so approving them in the same batch restores their dependents.
        var waiting = selected.Where(entry => entry.Task.IsWaiting()).Select(entry => entry.Task.TaskId).ToHashSet();
        foreach (var (task, plan) in selected.OrderBy(entry => entry.Plan.PlanId).ThenBy(entry => entry.Task.Sequence))
        {
            if (request.Decision == TaskApproval.Rejected && waiting.Contains(task.TaskId) && task.IsSkippedByDependency())
            {
                updated++;
                continue;
            }

            try
            {
                await ApplyDecisionAsync(task, plan, developerId, request.Decision, request.Comment);
                updated++;
            }
            catch (AppException exception) when (exception.StatusCode == StatusCodes.Status409Conflict)
            {
                skipped.Add($"{task.Title}: {exception.Message}");
            }
        }

        await SaveAsync(developerId);
        return new BulkDecisionResult(updated, skipped);
    }

    /// <summary>A retry always returns to AwaitingApproval.</summary>
    public async Task<TaskDto> RetryAsync(int taskId, bool overwriteLocalValues = false)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (task, plan) = await _queries.LoadAsync(taskId);

        if (task.Status is not (TaskStates.Failed or TaskStates.Skipped))
        {
            throw AppException.Conflict("Only failed or skipped tasks can be retried.");
        }

        await EnsureCanRunAsync(task, plan);
        if (overwriteLocalValues && !task.HasEnvConflict())
        {
            throw AppException.Conflict("There are no local .env values to overwrite for this task.");
        }

        task.OverwriteLocalValues = overwriteLocalValues;
        task.ParametersHash = PlanBuilder.HashParameters(task);
        task.Retry(overwriteLocalValues ? "Approving this task replaces the local .env values with the project's values." : null);
        await SaveAsync(developerId);
        return TaskMapper.ToDto(task, plan);
    }

    private async Task SaveAsync(int developerId)
    {
        await _tasks.SaveAsync();
        await _progress.RefreshAsync(developerId);
    }

    private async Task ApplyDecisionAsync(OnboardingTask task, SetupPlan plan, int developerId, string decision, string? comment)
    {
        await EnsureCanDecideAsync(task, plan, developerId, decision);
        task.Decide(decision);
        if (decision == TaskApproval.Rejected)
        {
            TaskDependencies.SkipDependents(task, plan);
        }
        else
        {
            TaskDependencies.RestoreDependents(task, plan);
        }

        _approvals.Add(new TaskApproval
        {
            TaskId = task.TaskId,
            DeveloperId = developerId,
            Decision = decision,
            ParametersHash = task.ParametersHash,
            Comment = comment?.Trim()
        });
        _logger.LogInformation("Task {TaskId} {Decision} by developer {DeveloperId}", task.TaskId, decision, developerId);
    }

    private async Task EnsureCanDecideAsync(OnboardingTask task, SetupPlan plan, int developerId, string decision)
    {
        if (plan.DeveloperId != developerId)
        {
            throw AppException.NotFound("Task was not found.");
        }

        if (plan.Status != SetupPlan.Active)
        {
            throw AppException.Conflict("This plan was replaced by a newer one.");
        }

        var approving = decision == TaskApproval.Approved;
        var allowed = approving
            ? new[] { TaskStates.AwaitingApproval, TaskStates.Rejected }
            : new[] { TaskStates.AwaitingApproval, TaskStates.Approved };
        if (!allowed.Contains(task.Status))
        {
            throw AppException.Conflict($"A {task.Status} task cannot be {decision.ToLowerInvariant()}.");
        }

        if (approving)
        {
            await EnsureCanRunAsync(task, plan);
        }
    }

    /// <summary>Refuses a task whose plan, project or prerequisite no longer allows it to run.</summary>
    private async Task EnsureCanRunAsync(OnboardingTask task, SetupPlan plan)
    {
        if (plan.Status != SetupPlan.Active || plan.Scan.Device.RevokedAt is not null)
        {
            throw AppException.Conflict("This plan is no longer active. Generate a new plan.");
        }

        var project = await _projects.Query()
            .Include(item => item.Repositories)
            .Include(item => item.Requirements)
            .Include(item => item.EnvironmentVariables)
            .Include(item => item.DeveloperProjects)
            .AsSplitQuery()
            .FirstAsync(item => item.ProjectId == plan.ProjectId);
        if (project.IsArchived || !project.DeveloperProjects.Any(link => link.DeveloperId == plan.DeveloperId))
        {
            throw AppException.Conflict("This project is no longer assigned to you.");
        }

        if (!PlanBuilder.StillMatches(task, project))
        {
            throw AppException.Conflict("The project changed after this plan was created. Generate a new plan.");
        }

        if (TaskDependencies.FindRejectedPrerequisite(task, plan) is { } prerequisite)
        {
            throw AppException.Conflict($"Approve \"{prerequisite.Title}\" first. This task depends on it.");
        }
    }
}
