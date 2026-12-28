using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services;

/// <summary>How tasks in one plan wait for, skip and restore each other.</summary>
public static class TaskDependencies
{
    private static readonly string[] BlockingVerification = [TaskStates.AwaitingApproval, TaskStates.Approved, TaskStates.Running];
    private static readonly string[] BlockingTask = [.. BlockingVerification, TaskStates.Failed, TaskStates.Rejected, TaskStates.Skipped];

    /// <summary>Explains why an approved task cannot run yet, or null when it is eligible.</summary>
    public static string? FindBlockedReason(OnboardingTask task, IEnumerable<OnboardingTask> planTasks)
    {
        if (string.IsNullOrEmpty(task.DependsOn))
        {
            return null;
        }

        var dependencies = task.Dependencies().ToHashSet();
        // Verification is read-only, so it still runs after a prerequisite was rejected or failed.
        var blocking = task.ActionType == TaskActions.VerifyEnvironment ? BlockingVerification : BlockingTask;
        var blocker = planTasks
            .Where(other => dependencies.Contains(other.Sequence) && blocking.Contains(other.Status))
            .OrderBy(other => other.Sequence)
            .FirstOrDefault();
        return blocker is null ? null : $"Waiting for \"{blocker.Title}\" ({blocker.Status}).";
    }

    public static OnboardingTask? FindRejectedPrerequisite(OnboardingTask task, SetupPlan plan)
    {
        if (task.ActionType == TaskActions.VerifyEnvironment)
        {
            return null;
        }

        var dependencies = task.Dependencies().ToHashSet();
        return plan.Tasks.FirstOrDefault(other => dependencies.Contains(other.Sequence) && other.Status == TaskStates.Rejected);
    }

    public static void SkipDependents(OnboardingTask task, SetupPlan plan)
    {
        foreach (var dependent in FindDependents(task, plan).Where(other => other.IsWaiting()))
        {
            dependent.SkipBecauseRejected(task);
            SkipDependents(dependent, plan);
        }
    }

    public static void RestoreDependents(OnboardingTask task, SetupPlan plan)
    {
        foreach (var dependent in FindDependents(task, plan).Where(other => other.IsSkippedByDependency()))
        {
            var dependencies = dependent.Dependencies().ToHashSet();
            var stillBlocked = plan.Tasks.Any(other => dependencies.Contains(other.Sequence)
                && (other.Status == TaskStates.Rejected || other.HasDependencySkipNote()));
            if (stillBlocked)
            {
                continue;
            }

            dependent.AwaitApproval();
            RestoreDependents(dependent, plan);
        }
    }

    private static List<OnboardingTask> FindDependents(OnboardingTask task, SetupPlan plan) =>
        plan.Tasks.Where(other => other.ActionType != TaskActions.VerifyEnvironment && other.Dependencies().Contains(task.Sequence)).ToList();
}
