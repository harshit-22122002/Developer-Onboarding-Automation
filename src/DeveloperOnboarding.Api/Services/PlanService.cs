using System.Collections.Concurrent;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Data;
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

    private readonly IRepository<SetupPlan> _plans;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly PlanInputLoader _inputs;
    private readonly AIService _ai;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingProgressService _progress;
    private readonly TaskExpiryService _expiry;
    private readonly ProjectChangeService _changes;

    public PlanService(IRepository<SetupPlan> plans, IRepository<OnboardingTask> tasks, PlanInputLoader inputs, AIService ai,
        CurrentUser currentUser, OnboardingProgressService progress, TaskExpiryService expiry, ProjectChangeService changes)
    {
        _plans = plans;
        _tasks = tasks;
        _inputs = inputs;
        _ai = ai;
        _currentUser = currentUser;
        _progress = progress;
        _expiry = expiry;
        _changes = changes;
    }

    public async Task<EnvironmentAnalysis> AnalyzeAsync(int deviceId, int projectId)
    {
        var (device, project, scan) = await _inputs.LoadAsync(deviceId, projectId);
        var items = PlanBuilder.Analyze(scan, PlanBuilder.EffectiveRequirements(project));
        var (summary, source) = await _ai.SummarizeAnalysisAsync(items, scan.OperatingSystem);
        return new EnvironmentAnalysis(device.DeviceId, project.ProjectId, scan.ScanId, summary,
            items.Count(item => item.Status != SoftwareStatuses.Installed), source, items,
            await _changes.ConflictsAsync(device.DeveloperId, projectId));
    }

    public async Task<PlanDto> GenerateAsync(int deviceId, int projectId)
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var (_, project, scan) = await _inputs.LoadAsync(deviceId, projectId);
        await _expiry.FailDisconnectedAsync(developerId);
        var unknown = PlanBuilder.Analyze(scan, PlanBuilder.EffectiveRequirements(project))
            .Where(item => item.Status == SoftwareStatuses.Unknown)
            .Select(item => item.Software)
            .ToList();

        var fingerprint = PlanBuilder.ProjectFingerprint(project);
        var cleanUp = project.EnvironmentVariables.Count == 0 && await HasWrittenEnvFileAsync(deviceId, projectId);
        var identity = await _inputs.LoadGitIdentityAsync(developerId);
        var tasks = cleanUp
            ? PlanBuilder.BuildTasksWithEnvCleanup(scan, project, identity)
            : PlanBuilder.BuildTasks(scan, project, identity);

        // The AI can take seconds, so the current plan is read only afterwards: the agent may claim a task meanwhile.
        var explanation = await _ai.DescribePlanAsync(project.Name, scan.OperatingSystem, tasks);
        ApplyExplanation(tasks, explanation);
        var repair = unknown.Select(name =>
            $"Could not check {name}. Repair the install so the version command runs, then scan again.").ToList();
        var summary = repair.Count == 0 ? explanation.Summary : $"{explanation.Summary} {string.Join(" ", repair)}";
        var plan = new SetupPlan
        {
            DeveloperId = developerId,
            ProjectId = project.ProjectId,
            ScanId = scan.ScanId,
            Summary = summary,
            Source = explanation.Source,
            Tasks = tasks
        };

        await ReplaceActivePlanAsync(plan, deviceId, fingerprint);
        await _progress.RefreshAsync(developerId);

        var saved = await _plans.Query().WithDetails().FirstAsync(item => item.PlanId == plan.PlanId);
        var warnings = await _changes.ConflictsAsync(developerId, projectId);
        warnings.AddRange(repair);
        return TaskMapper.ToDto(saved) with { Warnings = warnings };
    }

    private static void ApplyExplanation(List<OnboardingTask> tasks, PlanExplanation explanation)
    {
        foreach (var task in tasks)
        {
            if (!explanation.Tasks.TryGetValue(task.Sequence, out var text))
            {
                continue;
            }

            // Safety notes stay; the AI explanation is appended.
            task.Description = text.Description is null ? task.Description : $"{task.Description} {text.Description}";
            task.Reason = text.Reason ?? task.Reason;
        }
    }

    private async Task<bool> HasWrittenEnvFileAsync(int deviceId, int projectId)
    {
        var completed = await _tasks.Query()
            .Where(task => task.ActionType == TaskActions.WriteEnvFile && task.Status == TaskStates.Completed
                && task.Plan.ProjectId == projectId && task.Plan.Scan.DeviceId == deviceId)
            .Select(task => new { task.RepositoryId, task.CompletedAt, task.RemoveManagedVariables })
            .ToListAsync();
        return completed
            .GroupBy(task => task.RepositoryId)
            .Select(group => group.OrderByDescending(task => task.CompletedAt).First())
            .Any(task => !task.RemoveManagedVariables);
    }

    /// <summary>Saves the plan and supersedes the one it replaces, one request at a time per developer and project.</summary>
    private async Task ReplaceActivePlanAsync(SetupPlan plan, int deviceId, string fingerprint)
    {
        // In-process only: running several API instances would need a database lock instead.
        var gate = PlanGates.GetOrAdd((plan.DeveloperId, plan.ProjectId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            var current = await _inputs.LoadProjectAsync(plan.ProjectId, plan.DeveloperId)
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
            .Include(plan => plan.Tasks)
            .Where(plan => plan.DeveloperId == developerId && plan.ProjectId == projectId && plan.Status == SetupPlan.Active
                && (plan.Scan.DeviceId == deviceId || plan.Scan.Device.RevokedAt != null))
            .ToListAsync();
        if (previous.SelectMany(plan => plan.Tasks).Any(task => task.Status == TaskStates.Running))
        {
            throw AppException.Conflict("A task from the current plan is running. Wait for it to finish first.");
        }

        foreach (var oldPlan in previous)
        {
            oldPlan.Status = SetupPlan.Superseded;
            foreach (var task in oldPlan.Tasks.Where(task => TaskStates.Open.Contains(task.Status)))
            {
                task.Skip("A newer plan replaced this one.");
            }
        }
    }
}
