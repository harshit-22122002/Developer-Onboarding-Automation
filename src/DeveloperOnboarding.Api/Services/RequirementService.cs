using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

public class RequirementService
{
    private readonly IRepository<SoftwareRequirement> _requirements;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<AIPlan> _plans;
    private readonly ProjectService _projects;
    private readonly ProjectChangeService _changes;
    private readonly OnboardingPolicy _policy;

    public RequirementService(
        IRepository<SoftwareRequirement> requirements,
        IRepository<OnboardingTask> tasks,
        IRepository<AIPlan> plans,
        ProjectService projects,
        ProjectChangeService changes,
        IOptions<OnboardingPolicy> policy)
    {
        _requirements = requirements;
        _tasks = tasks;
        _plans = plans;
        _projects = projects;
        _changes = changes;
        _policy = policy.Value;
    }

    public static RequirementDto ToDto(SoftwareRequirement item) =>
        new(item.RequirementId, item.ProjectId, item.Category, item.SoftwareKey, item.SoftwareName,
            item.RequiredVersion, item.VersionRule, item.ApprovedSource, item.Revision);

    public async Task<List<RequirementDto>> GetAsync(int projectId)
    {
        await _projects.RequireAccessAsync(projectId);
        var requirements = await _requirements.Query()
            .Where(item => item.ProjectId == projectId)
            .OrderBy(item => item.SoftwareName)
            .ToListAsync();
        return requirements.Select(ToDto).ToList();
    }

    public async Task<RequirementDto> AddAsync(int projectId, SaveRequirementRequest request)
    {
        await _projects.RequireAccessAsync(projectId);
        var requirement = new SoftwareRequirement { ProjectId = projectId };
        Apply(requirement, request);
        await EnsureUniqueAsync(requirement);
        _requirements.Add(requirement);
        await _changes.MarkOutdatedAsync(projectId, $"{requirement.SoftwareName} was added to the project requirements.");
        await _requirements.SaveAsync();
        await _changes.RefreshProgressAsync(projectId);
        return await WithWarningsAsync(requirement);
    }

    /// <summary>Changing a requirement changes task parameters, so open tasks need a fresh approval.</summary>
    public async Task<RequirementDto> UpdateAsync(int requirementId, SaveRequirementRequest request)
    {
        var requirement = await FindAsync(requirementId);
        var revision = Revisions.Next(requirement.Revision, request.Revision, "requirement");
        var before = ToDto(requirement);
        Apply(requirement, request);
        if (ToDto(requirement) == before)
        {
            return before;
        }

        await EnsureUniqueAsync(requirement);
        requirement.Revision = revision;
        var keyChanged = before.SoftwareKey != requirement.SoftwareKey;
        var versionChanged = before.RequiredVersion != requirement.RequiredVersion || before.VersionRule != requirement.VersionRule;
        if (keyChanged || versionChanged)
        {
            await UpdatePlansAsync(requirement, before.SoftwareKey, keyChanged);
        }

        await _requirements.SaveAsync();
        await _changes.RefreshProgressAsync(requirement.ProjectId);
        return await WithWarningsAsync(requirement);
    }

    private async Task UpdatePlansAsync(SoftwareRequirement requirement, string previousKey, bool keyChanged)
    {
        var plans = await _plans.Query()
            .Where(item => item.ProjectId == requirement.ProjectId && item.Status == AIPlan.Active)
            .Include(item => item.Tasks)
            .Include(item => item.Scan).ThenInclude(item => item.InstalledSoftware)
            .AsSplitQuery()
            .ToListAsync();

        foreach (var plan in plans)
        {
            var installed = plan.Scan.InstalledSoftware
                .Where(item => item.SoftwareKey == requirement.SoftwareKey && item.Version.Length > 0)
                .Select(item => item.Version)
                .ToList();
            var satisfiedBy = installed.FirstOrDefault(version =>
                VersionRules.IsSatisfied(version, requirement.RequiredVersion, requirement.VersionRule));
            var task = plan.Tasks.FirstOrDefault(item => item.SoftwareKey == previousKey || item.SettingKey == previousKey);

            if (keyChanged)
            {
                if (task is not null && IsWaiting(task))
                {
                    task.Skip("The requirement was replaced.");
                }

                await _changes.MarkOutdatedAsync(plan, $"A requirement was changed to {requirement.SoftwareName}.");
                continue;
            }

            if (task is null || !IsWaiting(task))
            {
                // No open task covers this tool, so a new plan is needed unless the computer already meets it.
                if (satisfiedBy is null)
                {
                    await _changes.MarkOutdatedAsync(plan, $"{requirement.SoftwareName} now requires {requirement.RequiredVersion} ({requirement.VersionRule}).");
                }

                continue;
            }

            task.TargetVersion = requirement.RequiredVersion;
            task.VersionRule = requirement.VersionRule;
            task.IsPrerequisite = false;
            task.Title = PlanBuilder.SoftwareTitle(task.ActionType, requirement);
            task.Description = PlanBuilder.SoftwareDescription(requirement);
            task.Reason = task.CurrentVersion is null
                ? $"{requirement.SoftwareName} was not found on this computer."
                : $"Installed version {task.CurrentVersion} does not satisfy {requirement.RequiredVersion} ({requirement.VersionRule}).";
            task.ParametersHash = PlanBuilder.HashParameters(task);
            if (satisfiedBy is not null)
            {
                if (DateTime.UtcNow - plan.Scan.ScannedAt > _policy.ScanMaxAge)
                {
                    plan.OutdatedReason = $"{requirement.SoftwareName} cannot be confirmed from a scan older than {_policy.ScanMaxAge.TotalHours:0} hours.";
                    continue;
                }

                task.Status = TaskStates.Completed;
                task.CompletedAt = DateTime.UtcNow;
                task.StatusNote = $"Already met: {requirement.SoftwareName} {satisfiedBy} is installed.";
                continue;
            }

            task.Status = TaskStates.AwaitingApproval;
            task.StatusNote = "The requirement changed. Review and approve this task again.";
        }
    }

    private static bool IsWaiting(OnboardingTask task) => task.Status is TaskStates.AwaitingApproval or TaskStates.Approved;

    public async Task DeleteAsync(int requirementId)
    {
        var requirement = await FindAsync(requirementId);
        var tasks = await _tasks.Query()
            .Where(item => item.Plan.ProjectId == requirement.ProjectId
                && (item.SoftwareKey == requirement.SoftwareKey || item.SettingKey == requirement.SoftwareKey)
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();
        foreach (var task in tasks)
        {
            task.Skip("The requirement was removed.");
            var planTasks = await _tasks.Query().Where(item => item.PlanId == task.PlanId).ToListAsync();
            TaskMapper.SkipDependents(task, planTasks);
        }

        _requirements.Remove(requirement);
        await _changes.MarkOutdatedAsync(requirement.ProjectId, $"{requirement.SoftwareName} was removed from the project requirements.");
        await _requirements.SaveAsync();
        await _changes.RefreshProgressAsync(requirement.ProjectId);
    }

    private async Task<RequirementDto> WithWarningsAsync(SoftwareRequirement requirement)
    {
        var warnings = requirement.Category == SoftwareRequirement.SoftwareCategory
            ? (await _changes.ProjectConflictsAsync(requirement.ProjectId))
                .Where(text => text.StartsWith($"{requirement.SoftwareName} conflict", StringComparison.Ordinal)).ToList()
            : new List<string>();
        return ToDto(requirement) with { Warnings = warnings };
    }

    private async Task<SoftwareRequirement> FindAsync(int requirementId) =>
        await _requirements.Query().FirstOrDefaultAsync(item => item.RequirementId == requirementId && !item.Project.IsArchived)
        ?? throw AppException.NotFound("Requirement was not found.");

    private async Task EnsureUniqueAsync(SoftwareRequirement requirement)
    {
        if (await _requirements.Query().AnyAsync(item => item.ProjectId == requirement.ProjectId
            && item.SoftwareKey == requirement.SoftwareKey && item.RequirementId != requirement.RequirementId))
        {
            throw AppException.Taken("softwareKey", "This project already has a requirement for that item.");
        }
    }

    private static void Apply(SoftwareRequirement requirement, SaveRequirementRequest request)
    {
        var category = string.IsNullOrWhiteSpace(request.Category) ? SoftwareRequirement.SoftwareCategory : request.Category;
        if (category == SoftwareRequirement.SettingCategory)
        {
            var setting = SoftwareCatalog.FindSetting(request.SoftwareKey)
                ?? throw AppException.Invalid("softwareKey", "Setting is not on the approved list.");
            requirement.Category = category;
            requirement.SoftwareKey = setting.Key;
            requirement.SoftwareName = setting.Name;
            requirement.RequiredVersion = "Enabled";
            requirement.VersionRule = VersionRules.Latest;
            requirement.ApprovedSource = "Built-in agent setting";
            return;
        }

        if (category != SoftwareRequirement.SoftwareCategory)
        {
            throw AppException.Invalid("category", "Category must be Software or Setting.");
        }

        var software = SoftwareCatalog.FindSoftware(request.SoftwareKey)
            ?? throw AppException.Invalid("softwareKey", "Software is not on the approved catalog.");
        var rule = string.IsNullOrWhiteSpace(request.VersionRule) ? VersionRules.Minimum : request.VersionRule;
        if (!VersionRules.All.Contains(rule))
        {
            throw AppException.Invalid("versionRule", "Version rule must be Minimum, Exact or Latest.");
        }

        var version = rule == VersionRules.Latest ? "Latest approved" : request.RequiredVersion?.Trim();
        if (!VersionRules.IsValidRequirement(version, rule))
        {
            throw AppException.Invalid("requiredVersion", "Enter a version such as 20.x or 8.0. A wildcard x can only be the last part.");
        }

        if (rule != VersionRules.Latest && software.Available is { } available && !available.Provides(version!, rule))
        {
            throw AppException.Invalid("requiredVersion",
                $"The approved installer for {software.Name} provides {available.Describe()}. Choose a version in that range.");
        }

        requirement.Category = category;
        requirement.SoftwareKey = software.Key;
        requirement.SoftwareName = software.Name;
        requirement.RequiredVersion = version!;
        requirement.VersionRule = rule;
        requirement.ApprovedSource = string.IsNullOrWhiteSpace(request.ApprovedSource) ? software.ApprovedSource : request.ApprovedSource.Trim();
    }
}
