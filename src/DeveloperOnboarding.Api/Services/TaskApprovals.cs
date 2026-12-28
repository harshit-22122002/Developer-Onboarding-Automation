using DeveloperOnboarding.Api.Entities;

namespace DeveloperOnboarding.Api.Services;

public static class TaskApprovals
{
    /// <summary>The latest decision must be an approval of exactly the current parameters.</summary>
    public static bool HasValidApproval(OnboardingTask task)
    {
        var latest = FindLatest(task);
        return latest is not null
            && latest.Decision == TaskApproval.Approved
            && latest.ParametersHash == task.ParametersHash
            && task.ParametersHash == PlanBuilder.HashParameters(task);
    }

    public static TaskApproval? FindLatest(OnboardingTask task) =>
        task.Approvals.OrderByDescending(approval => approval.ApprovalId).FirstOrDefault();
}
