using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Admin and developer dashboards plus the onboarding history feed.</summary>
public class DashboardService
{
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<Device> _devices;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<TaskApproval> _approvals;
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly IRepository<EnvironmentScan> _scans;
    private readonly IRepository<SetupPlan> _plans;
    private readonly DeveloperService _developerService;
    private readonly CurrentUser _currentUser;

    public DashboardService(
        IRepository<Developer> developers,
        IRepository<Project> projects,
        IRepository<Device> devices,
        IRepository<OnboardingTask> tasks,
        IRepository<TaskApproval> approvals,
        IRepository<TaskExecutionLog> logs,
        IRepository<EnvironmentScan> scans,
        IRepository<SetupPlan> plans,
        DeveloperService developerService,
        CurrentUser currentUser)
    {
        _developers = developers;
        _projects = projects;
        _devices = devices;
        _tasks = tasks;
        _approvals = approvals;
        _logs = logs;
        _scans = scans;
        _plans = plans;
        _developerService = developerService;
        _currentUser = currentUser;
    }

    public async Task<AdminDashboardDto> GetAdminAsync()
    {
        var developers = await _developerService.GetAllAsync();
        var active = developers.Where(item => item.IsActive).ToList();
        var activeTasks = _tasks.Query().Where(item => item.Plan.Status == SetupPlan.Active && !item.Plan.Project.IsArchived
            && item.Plan.Developer.User.IsActive && item.Plan.Developer.DeveloperProjects.Any(link => link.ProjectId == item.Plan.ProjectId));

        var progress = await _projects.Query()
            .Where(item => !item.IsArchived)
            .OrderBy(item => item.Name)
            .Select(item => new ProjectProgressDto(
                item.ProjectId,
                item.Name,
                item.DeveloperProjects.Count,
                item.SetupPlans.Where(plan => plan.Status == SetupPlan.Active).SelectMany(plan => plan.Tasks).Count(task => task.Status == TaskStates.Completed),
                item.SetupPlans.Where(plan => plan.Status == SetupPlan.Active).SelectMany(plan => plan.Tasks).Count()))
            .ToListAsync();

        return new AdminDashboardDto(
            developers.Count,
            progress.Count,
            active.Sum(item => item.ConnectedDevices),
            active.Count(item => item.OnboardingStatus != Developer.Completed),
            await activeTasks.CountAsync(item => item.Status == TaskStates.Completed),
            await activeTasks.CountAsync(item => item.Status == TaskStates.Failed),
            active,
            await ActivityAsync(null, 15),
            progress);
    }

    public async Task<DeveloperDashboardDto> GetDeveloperAsync()
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var developer = await _developers.Query().FirstOrDefaultAsync(item => item.DeveloperId == developerId)
            ?? throw AppException.NotFound("Developer profile was not found.");
        var cutoff = DateTime.UtcNow - AgentConnection.HeartbeatTimeout;
        var statuses = await _tasks.Query()
            .Where(item => item.Plan.DeveloperId == developerId && item.Plan.Status == SetupPlan.Active && !item.Plan.Project.IsArchived
                && item.Plan.Developer.DeveloperProjects.Any(link => link.ProjectId == item.Plan.ProjectId))
            .Select(item => item.Status)
            .ToListAsync();

        return new DeveloperDashboardDto(
            developer.EmployeeCode,
            developer.OnboardingStatus,
            await _projects.Query().CountAsync(item => !item.IsArchived && item.DeveloperProjects.Any(link => link.DeveloperId == developerId)),
            await _devices.Query().CountAsync(item => item.DeveloperId == developerId && item.RevokedAt == null
                && item.Connection != null && item.Connection.LastHeartbeat >= cutoff),
            statuses.Count(item => item == TaskStates.AwaitingApproval),
            statuses.Count(item => item == TaskStates.Completed),
            statuses.Count(item => item == TaskStates.Failed),
            statuses.Count,
            await ActivityAsync(developerId, 10),
            await _plans.Query().CountAsync(item => item.DeveloperId == developerId && item.Status == SetupPlan.Active
                && item.OutdatedReason != null && item.Scan.Device.RevokedAt == null && !item.Project.IsArchived
                && item.Developer.DeveloperProjects.Any(link => link.ProjectId == item.ProjectId)));
    }

    public async Task<List<ActivityDto>> GetHistoryAsync(string? type = null) =>
        await ActivityAsync(await _currentUser.DeveloperScopeAsync(), 100, type);

    private async Task<List<ActivityDto>> ActivityAsync(int? developerId, int take, string? type = null)
    {
        var include = string.IsNullOrWhiteSpace(type) ? null : type.Trim();
        var registrations = include is not null && include != "Device" ? [] : await _devices.Query()
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .OrderByDescending(item => item.RegisteredAt).Take(take)
            .Select(item => new ActivityDto(item.RegisteredAt, "Device", "Registered device " + item.MachineName, item.Developer.User.Email, null, null))
            .ToListAsync();

        var scans = include is not null && include != "Scan" ? [] : await _scans.Query()
            .Where(item => developerId == null || item.Device.DeveloperId == developerId)
            .OrderByDescending(item => item.ScannedAt).Take(take)
            .Select(item => new ActivityDto(item.ScannedAt, "Scan", "Environment scan of " + item.MachineName, item.Device.Developer.User.Email, null, null))
            .ToListAsync();

        var plans = include is not null && include != "Plan" ? [] : await _plans.Query()
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .OrderByDescending(item => item.CreatedAt).Take(take)
            .Select(item => new ActivityDto(item.CreatedAt, "Plan", "Setup plan generated for " + item.Project.Name, item.Developer.User.Email, null, null))
            .ToListAsync();

        var approvals = include is not null && include != "Approval" ? [] : await _approvals.Query()
            .Where(item => developerId == null || item.DeveloperId == developerId)
            .OrderByDescending(item => item.DecidedAt).Take(take)
            .Select(item => new ActivityDto(item.DecidedAt, "Approval", item.Decision + ": " + item.Task.Title, item.Developer.User.Email, item.TaskId, item.Decision))
            .ToListAsync();

        var executions = include is not null && include != "Execution" ? [] : await _logs.Query()
            .Where(item => developerId == null || item.Task.Plan.DeveloperId == developerId)
            .OrderByDescending(item => item.LogId).Take(take)
            .Select(item => new ActivityDto(item.CompletedAt ?? item.StartedAt, "Execution", item.Result + ": " + item.Task.Title, item.Task.Plan.Developer.User.Email, item.TaskId, item.Result))
            .ToListAsync();

        return registrations.Concat(scans).Concat(plans).Concat(approvals).Concat(executions)
            .OrderByDescending(item => item.At)
            .Take(take)
            .ToList();
    }
}
