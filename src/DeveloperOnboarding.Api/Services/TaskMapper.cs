using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public static class TaskMapper
{
    public static IQueryable<AIPlan> WithDetails(this IQueryable<AIPlan> plans) =>
        plans
            .Include(item => item.Tasks)
            .Include(item => item.Project)
            .Include(item => item.Developer).ThenInclude(item => item.User)
            .Include(item => item.Scan).ThenInclude(item => item.Device)
            .AsSplitQuery();

    /// <summary>Explains why an approved task cannot run yet, or null when it is eligible.</summary>
    public static string? BlockedReason(OnboardingTask task, IEnumerable<OnboardingTask> planTasks)
    {
        if (string.IsNullOrEmpty(task.DependsOn))
        {
            return null;
        }

        var dependencies = task.Dependencies().ToHashSet();

        // Verification is read-only, so it still runs after a prerequisite was rejected or failed.
        var blocking = task.ActionType == TaskActions.VerifyEnvironment
            ? new[] { TaskStates.AwaitingApproval, TaskStates.Approved, TaskStates.Running }
            : new[] { TaskStates.AwaitingApproval, TaskStates.Approved, TaskStates.Running, TaskStates.Failed, TaskStates.Rejected, TaskStates.Skipped };

        var blocker = planTasks
            .Where(item => dependencies.Contains(item.Sequence) && blocking.Contains(item.Status))
            .OrderBy(item => item.Sequence)
            .FirstOrDefault();
        return blocker is null ? null : $"Waiting for \"{blocker.Title}\" ({blocker.Status}).";
    }

    /// <summary>Skips waiting tasks that cannot run because a prerequisite was skipped.</summary>
    public static void SkipDependents(OnboardingTask task, IEnumerable<OnboardingTask> planTasks)
    {
        foreach (var dependent in planTasks.Where(other =>
            other.ActionType != TaskActions.VerifyEnvironment
            && other.Status is TaskStates.AwaitingApproval or TaskStates.Approved
            && other.DependsOn.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Contains(task.Sequence)))
        {
            dependent.Status = TaskStates.Skipped;
            SkipDependents(dependent, planTasks);
        }
    }

    public static TaskDto ToDto(OnboardingTask task, AIPlan plan) =>
        new(task.TaskId, task.PlanId, task.Sequence, task.ActionType, task.Title, task.Description, task.Reason,
            task.SoftwareKey, task.CurrentVersion, task.TargetVersion, task.Status,
            task.Status is TaskStates.Approved or TaskStates.AwaitingApproval ? BlockedReason(task, plan.Tasks) : null,
            task.StartedAt, task.CompletedAt,
            plan.ProjectId, plan.Project.Name,
            plan.DeveloperId, plan.Developer.User.Email,
            plan.Scan.DeviceId, plan.Scan.Device.MachineName,
            task.StatusNote,
            task.ActionType == TaskActions.WriteEnvFile && task.Status == TaskStates.Failed && task.StatusNote == EnvConflict.Note);

    public static PlanDto ToDto(AIPlan plan) =>
        new(plan.PlanId, plan.ProjectId, plan.Project.Name, plan.DeveloperId, plan.Developer.User.Email,
            plan.Scan.DeviceId, plan.Scan.Device.MachineName, plan.Summary, plan.Source, plan.Status, plan.CreatedAt,
            plan.Tasks.OrderBy(task => task.Sequence).Select(task => ToDto(task, plan)).ToList(),
            plan.OutdatedReason);

    public static ExecutionLogDto ToDto(TaskExecutionLog log) =>
        new(log.LogId, log.TaskId, log.DeviceId, log.Result, log.Output, log.ErrorText, log.ExitCode,
            log.StartedAt, log.CompletedAt, log.AnalysisCause,
            log.AnalysisSteps?.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string>(),
            log.AnalysisSource);
}
