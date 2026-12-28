using System.Collections.Concurrent;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Scan vs. requirements analysis and setup plan generation.</summary>
public class PlanService
{
    private static readonly ConcurrentDictionary<(int DeveloperId, int ProjectId), SemaphoreSlim> PlanGates = new();

    private readonly IRepository<Project> _projects;
    private readonly IRepository<AIPlan> _plans;
    private readonly DeviceService _devices;
    private readonly EnvironmentService _environment;
    private readonly AIService _ai;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingProgressService _progress;
    private readonly AutomationManagementService _automation;

    public PlanService(
        IRepository<Project> projects,
        IRepository<AIPlan> plans,
        DeviceService devices,
        EnvironmentService environment,
        AIService ai,
        CurrentUser currentUser,
        OnboardingProgressService progress,
        AutomationManagementService automation)
    {
        _automation = automation;
        _projects = projects;
        _plans = plans;
        _devices = devices;
        _environment = environment;
        _ai = ai;
        _currentUser = currentUser;
        _progress = progress;
    }

    public async Task<EnvironmentAnalysis> AnalyzeAsync(int deviceId, int projectId)
    {
        var (device, project, scan) = await LoadAsync(deviceId, projectId);
        var items = PlanBuilder.Analyze(scan, project.SoftwareRequirements);
        var (summary, source) = await _ai.SummarizeAnalysisAsync(items, scan.OsInfo);
        return new EnvironmentAnalysis(device.DeviceId, project.ProjectId, scan.ScanId, summary,
            items.Count(item => item.Status != SoftwareStatuses.Installed), source, items);
    }

    public async Task<PlanDto> GenerateAsync(int deviceId, int projectId)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (_, project, scan) = await LoadAsync(deviceId, projectId);
        await _automation.FailDisconnectedAsync(developerId);

        // The AI can take seconds, so the current plan is read only afterwards: the agent may claim a task meanwhile.
        var tasks = PlanBuilder.BuildTasks(scan, project);
        var (summary, source) = await _ai.DescribePlanAsync(project.Name, scan.OsInfo, tasks);
        var plan = new AIPlan
        {
            DeveloperId = developerId,
            ProjectId = project.ProjectId,
            ScanId = scan.ScanId,
            Summary = summary,
            Source = source,
            Tasks = tasks
        };

        await ReplaceActivePlanAsync(plan, deviceId);
        await _progress.RefreshAsync(developerId);

        var saved = await _plans.Query().WithDetails().FirstAsync(item => item.PlanId == plan.PlanId);
        return TaskMapper.ToDto(saved);
    }

    /// <summary>Saves the plan and supersedes the one it replaces, one request at a time per developer and project.</summary>
    private async Task ReplaceActivePlanAsync(AIPlan plan, int deviceId)
    {
        // In-process only: running several API instances would need a database lock instead.
        var gate = PlanGates.GetOrAdd((plan.DeveloperId, plan.ProjectId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            await SupersedeActivePlansAsync(plan.DeveloperId, plan.ProjectId, deviceId);
            _plans.Add(plan);
            await _plans.SaveAsync();
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task SupersedeActivePlansAsync(int developerId, int projectId, int deviceId)
    {
        // Plans left on disconnected devices are replaced too, or they would hold back progress forever.
        var previous = await _plans.Query()
            .Include(item => item.Tasks)
            .Where(item => item.DeveloperId == developerId && item.ProjectId == projectId && item.Status == AIPlan.Active
                && (item.Scan.DeviceId == deviceId || item.Scan.Device.RevokedAt != null))
            .ToListAsync();
        if (previous.SelectMany(item => item.Tasks).Any(task => task.Status == TaskStates.Running))
        {
            throw AppException.Conflict("A task from the current plan is running. Wait for it to finish first.");
        }

        foreach (var oldPlan in previous)
        {
            oldPlan.Status = AIPlan.Superseded;
            foreach (var task in oldPlan.Tasks.Where(task => TaskStates.Open.Contains(task.Status)))
            {
                task.Status = TaskStates.Skipped;
            }
        }
    }

    private async Task<(Device Device, Project Project, EnvironmentScan Scan)> LoadAsync(int deviceId, int projectId)
    {
        var device = await _devices.RequireAccessAsync(deviceId);
        if (device.RevokedAt is not null)
        {
            throw AppException.Conflict("This device was disconnected.");
        }

        var project = await _projects.Query()
            .Include(item => item.SoftwareRequirements)
            .Include(item => item.Repositories)
            .Include(item => item.EnvironmentVariables)
            .AsSplitQuery()
            .FirstOrDefaultAsync(item => item.ProjectId == projectId && !item.IsArchived
                && item.DeveloperProjects.Any(link => link.DeveloperId == device.DeveloperId))
            ?? throw AppException.NotFound("Project is not assigned to the developer who owns this device.");

        var scan = await _environment.LatestScanAsync(deviceId)
            ?? throw AppException.Conflict("Scan the computer before analysing it.");
        return (device, project, scan);
    }
}
