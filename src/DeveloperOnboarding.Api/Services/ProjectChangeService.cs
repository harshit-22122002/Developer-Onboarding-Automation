using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Keeps setup plans in step with project edits and finds conflicting requirements across projects.</summary>
public class ProjectChangeService
{
    private readonly IRepository<AIPlan> _plans;
    private readonly IRepository<DeveloperProject> _assignments;
    private readonly IRepository<SoftwareRequirement> _requirements;
    private readonly OnboardingProgressService _progress;
    private readonly NotificationService _notifications;

    public ProjectChangeService(IRepository<AIPlan> plans, IRepository<DeveloperProject> assignments,
        IRepository<SoftwareRequirement> requirements, OnboardingProgressService progress, NotificationService notifications)
    {
        _notifications = notifications;
        _plans = plans;
        _assignments = assignments;
        _requirements = requirements;
        _progress = progress;
    }

    /// <summary>Marks the project's active plans as out of date. Saved with the caller's change.</summary>
    public async Task MarkOutdatedAsync(int projectId, string reason)
    {
        var plans = await _plans.Query().Where(item => item.ProjectId == projectId && item.Status == AIPlan.Active).ToListAsync();
        foreach (var plan in plans)
        {
            await MarkOutdatedAsync(plan, reason);
        }
    }

    /// <summary>Tells the developer only when a current plan first becomes outdated.</summary>
    public async Task MarkOutdatedAsync(AIPlan plan, string reason)
    {
        var first = plan.OutdatedReason is null;
        plan.OutdatedReason = reason.Length > 300 ? reason[..300] : reason;
        if (first)
        {
            await _notifications.PlanOutdatedAsync(plan, plan.OutdatedReason);
        }
    }

    /// <summary>Recalculates onboarding status for everyone assigned to the project.</summary>
    public async Task RefreshProgressAsync(int projectId)
    {
        var developers = await _assignments.Query().Where(item => item.ProjectId == projectId).Select(item => item.DeveloperId).ToListAsync();
        foreach (var developerId in developers)
        {
            await _progress.RefreshAsync(developerId);
        }
    }

    /// <summary>Requirements in the developer's projects that one installed version cannot satisfy together.</summary>
    public async Task<List<string>> ConflictsAsync(int developerId, int? projectId = null)
    {
        var projectIds = await _assignments.Query()
            .Where(item => item.DeveloperId == developerId && !item.Project.IsArchived)
            .Select(item => item.ProjectId)
            .ToListAsync();
        return await ConflictsAsync(projectIds, projectId);
    }

    public async Task<List<string>> ConflictsAsync(IReadOnlyCollection<int> projectIds, int? projectId = null)
    {
        if (projectIds.Count < 2)
        {
            return new List<string>();
        }

        return Compare(await LoadRequirementsAsync(projectIds), projectId);
    }

    /// <summary>Conflicts this project has with the other projects of its developers.</summary>
    public async Task<List<string>> ProjectConflictsAsync(int projectId)
    {
        var developerIds = await _assignments.Query().Where(item => item.ProjectId == projectId).Select(item => item.DeveloperId).ToListAsync();
        if (developerIds.Count == 0)
        {
            return new List<string>();
        }

        var assignments = await _assignments.Query()
            .Where(item => developerIds.Contains(item.DeveloperId) && !item.Project.IsArchived)
            .Select(item => new { item.DeveloperId, item.ProjectId })
            .ToListAsync();
        var requirements = await LoadRequirementsAsync(assignments.Select(item => item.ProjectId).Distinct().ToList());
        var conflicts = new List<string>();
        foreach (var developerId in developerIds)
        {
            var assigned = assignments.Where(item => item.DeveloperId == developerId).Select(item => item.ProjectId).ToHashSet();
            conflicts.AddRange(Compare(requirements.Where(item => assigned.Contains(item.ProjectId)).ToList(), projectId));
        }

        return conflicts.Distinct().ToList();
    }

    private Task<List<RequirementRow>> LoadRequirementsAsync(IReadOnlyCollection<int> projectIds) =>
        _requirements.Query()
            .Where(item => projectIds.Contains(item.ProjectId) && item.Category == SoftwareRequirement.SoftwareCategory)
            .Select(item => new RequirementRow(item.ProjectId, item.Project.Name, item.SoftwareKey, item.SoftwareName, item.RequiredVersion, item.VersionRule))
            .ToListAsync();

    private static List<string> Compare(IReadOnlyCollection<RequirementRow> requirements, int? projectId)
    {
        var conflicts = new List<string>();
        foreach (var group in requirements.GroupBy(item => item.SoftwareKey))
        {
            // Side-by-side tools can have both versions installed.
            if (SoftwareCatalog.FindSoftware(group.Key) is not { SideBySide: false })
            {
                continue;
            }

            var list = group.OrderBy(item => item.Project).ToList();
            for (var i = 0; i < list.Count; i++)
            {
                for (var j = i + 1; j < list.Count; j++)
                {
                    var (a, b) = (list[i], list[j]);
                    if ((projectId is null || a.ProjectId == projectId || b.ProjectId == projectId)
                        && !VersionRules.AreCompatible(a.RequiredVersion, a.VersionRule, b.RequiredVersion, b.VersionRule))
                    {
                        conflicts.Add($"{a.SoftwareName} conflict: {a.Project} needs {a.RequiredVersion} ({a.VersionRule}) and {b.Project} needs {b.RequiredVersion} ({b.VersionRule}).");
                    }
                }
            }
        }

        return conflicts;
    }

    private sealed record RequirementRow(int ProjectId, string Project, string SoftwareKey, string SoftwareName, string RequiredVersion, string VersionRule);
}
