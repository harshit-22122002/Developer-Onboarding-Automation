using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>
/// A developer is Completed when every assigned project has an active plan whose tasks all completed.
/// </summary>
public class OnboardingProgressService
{
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<SetupPlan> _plans;

    private readonly NotificationService _notifications;

    public OnboardingProgressService(IRepository<Developer> developers, IRepository<SetupPlan> plans, NotificationService notifications)
    {
        _developers = developers;
        _plans = plans;
        _notifications = notifications;
    }

    public async Task RefreshAsync(int developerId)
    {
        var developer = await _developers.Query()
            .Include(item => item.DeveloperProjects).ThenInclude(item => item.Project)
            .Include(item => item.Devices)
            .FirstOrDefaultAsync(item => item.DeveloperId == developerId);
        if (developer is null)
        {
            return;
        }

        var plans = await _plans.Query()
            .Include(item => item.Tasks)
            .Where(item => item.DeveloperId == developerId && item.Status == SetupPlan.Active)
            .ToListAsync();
        var projects = developer.DeveloperProjects.Where(item => !item.Project.IsArchived).Select(item => item.ProjectId).ToList();

        var completed = projects.Count > 0 && projects.All(projectId => plans.Any(plan =>
            plan.ProjectId == projectId && plan.OutdatedReason == null && plan.Tasks.All(task => task.Status == TaskStates.Completed)));

        if (completed && developer.OnboardingStatus != Developer.Completed)
        {
            developer.OverdueReminders = 0;
            developer.LastReminderAt = null;
            await _notifications.OnboardingCompletedAsync(developer,
                developer.DeveloperProjects.Where(item => !item.Project.IsArchived).Select(item => item.Project.Name).Order());
        }

        developer.OnboardingStatus = completed
            ? Developer.Completed
            : plans.Count > 0 || developer.Devices.Count > 0 ? Developer.InProgress : Developer.Pending;
        await _developers.SaveAsync();
    }
}
