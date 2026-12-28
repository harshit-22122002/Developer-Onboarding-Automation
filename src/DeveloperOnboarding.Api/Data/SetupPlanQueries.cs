using DeveloperOnboarding.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Data;

public static class SetupPlanQueries
{
    public static IQueryable<SetupPlan> WithDetails(this IQueryable<SetupPlan> plans) =>
        plans
            .Include(plan => plan.Tasks)
            .Include(plan => plan.Project)
            .Include(plan => plan.Developer).ThenInclude(developer => developer.User)
            .Include(plan => plan.Scan).ThenInclude(scan => scan.Device)
            .AsSplitQuery();
}

public static class RequirementQueries
{
    public static IQueryable<ProjectRequirement> SoftwareFor(this IQueryable<ProjectRequirement> requirements, int projectId) =>
        requirements.Where(requirement => requirement.ProjectId == projectId && requirement.Category == ProjectRequirement.SoftwareCategory);
}
