using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class RequirementService
{
    private readonly IRepository<SoftwareRequirement> _requirements;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly ProjectService _projects;

    public RequirementService(
        IRepository<SoftwareRequirement> requirements,
        IRepository<OnboardingTask> tasks,
        ProjectService projects)
    {
        _requirements = requirements;
        _tasks = tasks;
        _projects = projects;
    }

    public static RequirementDto ToDto(SoftwareRequirement item) =>
        new(item.RequirementId, item.ProjectId, item.Category, item.SoftwareKey, item.SoftwareName,
            item.RequiredVersion, item.VersionRule, item.ApprovedSource);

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
        await _requirements.SaveAsync();
        return ToDto(requirement);
    }

    /// <summary>Changing a requirement changes task parameters, so open tasks need a fresh approval.</summary>
    public async Task<RequirementDto> UpdateAsync(int requirementId, SaveRequirementRequest request)
    {
        var requirement = await FindAsync(requirementId);
        var previousKey = requirement.SoftwareKey;
        Apply(requirement, request);
        await EnsureUniqueAsync(requirement);

        var keyChanged = previousKey != requirement.SoftwareKey;
        var openTasks = await OpenTasksAsync(requirement.ProjectId, previousKey);
        foreach (var task in openTasks)
        {
            if (keyChanged)
            {
                task.Status = TaskStates.Skipped;
                await SkipDependentsAsync(task);
                continue;
            }

            if (task.TargetVersion != requirement.RequiredVersion || task.VersionRule != requirement.VersionRule)
            {
                task.TargetVersion = requirement.RequiredVersion;
                task.VersionRule = requirement.VersionRule;
                task.Title = PlanBuilder.SoftwareTitle(task.ActionType, requirement);
                task.Description = PlanBuilder.SoftwareDescription(requirement);
                task.ParametersHash = PlanBuilder.HashParameters(task);
                task.Status = TaskStates.AwaitingApproval;
            }
        }

        await _requirements.SaveAsync();
        return ToDto(requirement);
    }

    public async Task DeleteAsync(int requirementId)
    {
        var requirement = await FindAsync(requirementId);
        foreach (var task in await OpenTasksAsync(requirement.ProjectId, requirement.SoftwareKey))
        {
            task.Status = TaskStates.Skipped;
            await SkipDependentsAsync(task);
        }

        _requirements.Remove(requirement);
        await _requirements.SaveAsync();
    }

    private async Task SkipDependentsAsync(OnboardingTask task)
    {
        var planTasks = await _tasks.Query().Where(item => item.PlanId == task.PlanId).ToListAsync();
        TaskMapper.SkipDependents(task, planTasks);
    }

    private async Task<List<OnboardingTask>> OpenTasksAsync(int projectId, string softwareKey) =>
        await _tasks.Query()
            .Where(item => item.Plan.ProjectId == projectId
                && (item.SoftwareKey == softwareKey || item.SettingKey == softwareKey)
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();

    private async Task<SoftwareRequirement> FindAsync(int requirementId) =>
        await _requirements.Query().FirstOrDefaultAsync(item => item.RequirementId == requirementId)
        ?? throw AppException.NotFound("Requirement was not found.");

    private async Task EnsureUniqueAsync(SoftwareRequirement requirement)
    {
        if (await _requirements.Query().AnyAsync(item => item.ProjectId == requirement.ProjectId
            && item.SoftwareKey == requirement.SoftwareKey && item.RequirementId != requirement.RequirementId))
        {
            throw AppException.Conflict("This project already has a requirement for that item.");
        }
    }

    private static void Apply(SoftwareRequirement requirement, SaveRequirementRequest request)
    {
        var category = string.IsNullOrWhiteSpace(request.Category) ? SoftwareRequirement.SoftwareCategory : request.Category;
        if (category == SoftwareRequirement.SettingCategory)
        {
            var setting = SoftwareCatalog.FindSetting(request.SoftwareKey)
                ?? throw AppException.BadRequest("Setting is not on the approved list.");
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
            throw AppException.BadRequest("Category must be Software or Setting.");
        }

        var software = SoftwareCatalog.FindSoftware(request.SoftwareKey)
            ?? throw AppException.BadRequest("Software is not on the approved catalog.");
        var rule = string.IsNullOrWhiteSpace(request.VersionRule) ? VersionRules.Minimum : request.VersionRule;
        var version = rule == VersionRules.Latest ? "Latest approved" : request.RequiredVersion?.Trim();

        if (!VersionRules.IsValidRequirement(version, rule))
        {
            throw AppException.BadRequest("Enter a version such as 20.x or 8.0 with a Minimum, Exact or Latest rule.");
        }

        requirement.Category = category;
        requirement.SoftwareKey = software.Key;
        requirement.SoftwareName = software.Name;
        requirement.RequiredVersion = version!;
        requirement.VersionRule = rule;
        requirement.ApprovedSource = string.IsNullOrWhiteSpace(request.ApprovedSource) ? software.ApprovedSource : request.ApprovedSource.Trim();
    }
}
