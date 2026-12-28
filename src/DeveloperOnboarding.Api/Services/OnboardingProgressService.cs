using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>
/// A developer is Completed when every assigned project has an active plan whose tasks all completed.
/// </summary>
public class OnboardingProgressService
{
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<AIPlan> _plans;

    public OnboardingProgressService(IRepository<Developer> developers, IRepository<AIPlan> plans)
    {
        _developers = developers;
        _plans = plans;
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
            .Where(item => item.DeveloperId == developerId && item.Status == AIPlan.Active)
            .ToListAsync();
        var projects = developer.DeveloperProjects.Where(item => !item.Project.IsArchived).Select(item => item.ProjectId).ToList();

        var completed = projects.Count > 0 && projects.All(projectId => plans.Any(plan =>
            plan.ProjectId == projectId && plan.OutdatedReason == null && plan.Tasks.All(task => task.Status == TaskStates.Completed)));

        developer.OnboardingStatus = completed
            ? Developer.Completed
            : plans.Count > 0 || developer.Devices.Count > 0 ? Developer.InProgress : Developer.Pending;
        await _developers.SaveAsync();
    }
}
