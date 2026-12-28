using System.Collections.Concurrent;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Scan vs. requirements analysis and setup plan generation.</summary>
public class PlanService
{
    private static readonly ConcurrentDictionary<(int DeveloperId, int ProjectId), SemaphoreSlim> PlanGates = new();

    private readonly IRepository<Project> _projects;
    private readonly IRepository<AIPlan> _plans;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly DeviceService _devices;
    private readonly EnvironmentService _environment;
    private readonly AIService _ai;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingProgressService _progress;
    private readonly AutomationManagementService _automation;
    private readonly ProjectChangeService _changes;
    private readonly OnboardingPolicy _policy;

    public PlanService(
        IRepository<Project> projects,
        IRepository<AIPlan> plans,
        IRepository<OnboardingTask> tasks,
        DeviceService devices,
        EnvironmentService environment,
        AIService ai,
        CurrentUser currentUser,
        OnboardingProgressService progress,
        AutomationManagementService automation,
        ProjectChangeService changes,
        IOptions<OnboardingPolicy> policy)
    {
        _automation = automation;
        _projects = projects;
        _plans = plans;
        _tasks = tasks;
        _devices = devices;
        _environment = environment;
        _ai = ai;
        _currentUser = currentUser;
        _progress = progress;
        _changes = changes;
        _policy = policy.Value;
    }

    public async Task<EnvironmentAnalysis> AnalyzeAsync(int deviceId, int projectId)
    {
        var (device, project, scan) = await LoadAsync(deviceId, projectId);
        var items = PlanBuilder.Analyze(scan, PlanBuilder.EffectiveRequirements(project));
        var (summary, source) = await _ai.SummarizeAnalysisAsync(items, scan.OsInfo);
        return new EnvironmentAnalysis(device.DeviceId, project.ProjectId, scan.ScanId, summary,
            items.Count(item => item.Status != SoftwareStatuses.Installed), source, items,
            await _changes.ConflictsAsync(device.DeveloperId, projectId));
    }

    public async Task<PlanDto> GenerateAsync(int deviceId, int projectId)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (_, project, scan) = await LoadAsync(deviceId, projectId);
        await _automation.FailDisconnectedAsync(developerId);

        var analysis = PlanBuilder.Analyze(scan, PlanBuilder.EffectiveRequirements(project));
        var unknown = analysis.Where(item => item.Status == SoftwareStatuses.Unknown).Select(item => item.Software).ToList();

        var fingerprint = PlanBuilder.ProjectFingerprint(project);
        var cleanUp = project.EnvironmentVariables.Count == 0 && await HasWrittenEnvFileAsync(deviceId, projectId);

        // The AI can take seconds, so the current plan is read only afterwards: the agent may claim a task meanwhile.
        var tasks = PlanBuilder.BuildTasks(scan, project, cleanUp);
        var (summary, source) = await _ai.DescribePlanAsync(project.Name, scan.OsInfo, tasks);
        var repair = unknown.Select(name =>
            $"Could not check {name}. Repair the install so the version command runs, then scan again.").ToList();
        if (repair.Count > 0)
        {
            summary = $"{summary} {string.Join(" ", repair)}";
        }
        var plan = new AIPlan
        {
            DeveloperId = developerId,
            ProjectId = project.ProjectId,
            ScanId = scan.ScanId,
            Summary = summary,
            Source = source,
            Tasks = tasks
        };

        await ReplaceActivePlanAsync(plan, deviceId, fingerprint);
        await _progress.RefreshAsync(developerId);

        var saved = await _plans.Query().WithDetails().FirstAsync(item => item.PlanId == plan.PlanId);
        var warnings = await _changes.ConflictsAsync(developerId, projectId);
        warnings.AddRange(repair);
        return TaskMapper.ToDto(saved) with { Warnings = warnings };
    }

    private async Task<bool> HasWrittenEnvFileAsync(int deviceId, int projectId)
    {
        var completed = await _tasks.Query()
            .Where(item => item.ActionType == TaskActions.WriteEnvFile && item.Status == TaskStates.Completed
                && item.Plan.ProjectId == projectId && item.Plan.Scan.DeviceId == deviceId)
            .Select(item => new { item.RepositoryId, item.CompletedAt, item.RemoveManagedVariables })
            .ToListAsync();
        return completed
            .GroupBy(item => item.RepositoryId)
            .Select(group => group.OrderByDescending(item => item.CompletedAt).First())
            .Any(item => !item.RemoveManagedVariables);
    }

    /// <summary>Saves the plan and supersedes the one it replaces, one request at a time per developer and project.</summary>
    private async Task ReplaceActivePlanAsync(AIPlan plan, int deviceId, string fingerprint)
    {
        // In-process only: running several API instances would need a database lock instead.
        var gate = PlanGates.GetOrAdd((plan.DeveloperId, plan.ProjectId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            var current = await LoadProjectAsync(plan.ProjectId, plan.DeveloperId)
                ?? throw AppException.Conflict("This project is no longer assigned to you.");
            if (PlanBuilder.ProjectFingerprint(current) != fingerprint)
            {
                throw AppException.Conflict("The project changed while the plan was being created. Generate the plan again.");
            }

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
                task.Skip("A newer plan replaced this one.");
            }
        }
    }

    private Task<Project?> LoadProjectAsync(int projectId, int developerId) =>
        _projects.Query()
            .AsNoTracking()
            .Include(item => item.SoftwareRequirements)
            .Include(item => item.Repositories)
            .Include(item => item.EnvironmentVariables)
            .AsSplitQuery()
            .FirstOrDefaultAsync(item => item.ProjectId == projectId && !item.IsArchived
                && item.DeveloperProjects.Any(link => link.DeveloperId == developerId));

    private async Task<(Device Device, Project Project, EnvironmentScan Scan)> LoadAsync(int deviceId, int projectId)
    {
        var device = await _devices.RequireAccessAsync(deviceId);
        if (device.RevokedAt is not null)
        {
            throw AppException.Conflict("This device was disconnected.");
        }

        var project = await LoadProjectAsync(projectId, device.DeveloperId)
            ?? throw AppException.NotFound("Project is not assigned to the developer who owns this device.");

        var scan = await _environment.LatestScanAsync(deviceId)
            ?? throw AppException.Conflict("Scan the computer before analysing it.");
        if (DateTime.UtcNow - scan.ScannedAt > _policy.ScanMaxAge)
        {
            throw AppException.Conflict($"The last scan is more than {_policy.ScanMaxAge.TotalHours:0} hours old. Scan the computer again.");
        }

        return (device, project, scan);
    }
}
