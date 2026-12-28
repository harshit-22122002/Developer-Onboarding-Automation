using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services;

public static class TaskMapper
{
    public static TaskDto ToDto(OnboardingTask task, SetupPlan plan) =>
        new(task.TaskId, task.PlanId, task.Sequence, task.ActionType, task.Title, task.Description, task.Reason,
            task.SoftwareKey, task.CurrentVersion,
            task.ActionType == TaskActions.InstallDependencies ? null : task.TargetVersion, task.Status,
            task.IsWaiting() ? TaskDependencies.FindBlockedReason(task, plan.Tasks) : null,
            task.StartedAt, task.CompletedAt,
            plan.ProjectId, plan.Project.Name,
            plan.DeveloperId, plan.Developer.User.Email,
            plan.Scan.DeviceId, plan.Scan.Device.MachineName,
            task.StatusNote,
            task.Status == TaskStates.Failed && task.HasEnvConflict());

    public static PlanDto ToDto(SetupPlan plan) =>
        new(plan.PlanId, plan.ProjectId, plan.Project.Name, plan.DeveloperId, plan.Developer.User.Email,
            plan.Scan.DeviceId, plan.Scan.Device.MachineName, plan.Summary, plan.Source, plan.Status, plan.CreatedAt,
            plan.Tasks.OrderBy(task => task.Sequence).Select(task => ToDto(task, plan)).ToList(),
            plan.OutdatedReason);

    public static ExecutionLogDto ToDto(TaskExecutionLog log) =>
        new(log.LogId, log.TaskId, log.DeviceId, log.Result, log.Output, log.ErrorText, log.ExitCode,
            log.StartedAt, log.CompletedAt, log.AnalysisCause, ReadAnalysisSteps(log), log.AnalysisSource);

    public static List<string> ReadAnalysisSteps(TaskExecutionLog log) =>
        log.AnalysisSteps?.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string>();
}
