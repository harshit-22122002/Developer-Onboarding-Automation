using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Periodic compliance scans and reminders for overdue onboarding.</summary>
public class MonitoringService
{
    private readonly IRepository<Device> _devices;
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<SetupPlan> _plans;
    private readonly IRepository<Project> _projects;
    private readonly OffboardingService _offboarding;
    private readonly NotificationService _notifications;
    private readonly MonitoringOptions _options;

    public MonitoringService(IRepository<Device> devices, IRepository<Developer> developers, IRepository<SetupPlan> plans,
        IRepository<Project> projects, OffboardingService offboarding, NotificationService notifications,
        IOptions<MonitoringOptions> options)
    {
        _devices = devices;
        _developers = developers;
        _plans = plans;
        _projects = projects;
        _offboarding = offboarding;
        _notifications = notifications;
        _options = options.Value;
    }

    public async Task RunAsync(DateTime now)
    {
        await RequestDueScansAsync(now);
        await RemindOverdueAsync(now);
        await _devices.SaveAsync();
    }

    private async Task RequestDueScansAsync(DateTime now)
    {
        var online = now - AgentConnection.HeartbeatTimeout;
        var due = now.AddHours(-Math.Max(1, _options.ComplianceIntervalHours));
        var devices = await _devices.Query()
            .Where(device => device.RevokedAt == null && device.Developer.User.IsActive
                && device.Connection != null && device.Connection.LastHeartbeat >= online
                && (device.ScanRequestedAt == null || device.ScanRequestedAt < due)
                && !device.EnvironmentScans.Any(scan => scan.ScannedAt > due)
                && _plans.Query().Any(plan => plan.Scan.DeviceId == device.DeviceId && plan.Status == SetupPlan.Active))
            .ToListAsync();
        devices.ForEach(device => device.ScanRequestedAt = now);
    }

    /// <summary>Compares a new scan with the projects this computer has finished setting up. Saved with the scan.</summary>
    public async Task EvaluateAsync(Device device, EnvironmentScan scan)
    {
        var projectIds = await _plans.Query()
            .Where(plan => plan.Scan.DeviceId == device.DeviceId && plan.Status == SetupPlan.Active && plan.OutdatedReason == null
                && !plan.Project.IsArchived
                && plan.Project.DeveloperProjects.Any(link => link.DeveloperId == plan.DeveloperId)
                && plan.Tasks.All(task => task.Status == TaskStates.Completed))
            .Select(plan => plan.ProjectId)
            .ToListAsync();
        if (projectIds.Count == 0)
        {
            // Keep earlier issues until a finished plan can be checked again.
            return;
        }

        var projects = await _projects.Query().AsNoTracking()
            .Include(item => item.Requirements)
            .Include(item => item.Repositories)
            .Where(item => projectIds.Contains(item.ProjectId))
            .ToListAsync();
        var issues = projects
            .SelectMany(project => PlanBuilder.EffectiveRequirements(project)
                .Where(requirement => requirement.Category == ProjectRequirement.SoftwareCategory)
                .Select(requirement => (project, requirement, item: PlanBuilder.Analyze(scan, [requirement]).Single())))
            .Where(pair => pair.item.Status is SoftwareStatuses.Missing or SoftwareStatuses.Outdated)
            .Select(pair => $"{pair.project.Name}: {pair.item.Software} - {pair.item.Recommendation}")
            .Order()
            .ToList();

        var wasCompliant = device.ComplianceIssues.Length == 0;
        device.ComplianceCheckedAt = scan.ScannedAt;
        device.ComplianceIssues = string.Join('\n', issues);
        if (wasCompliant && issues.Count > 0)
        {
            var developer = await _developers.Query().Include(item => item.User).FirstAsync(item => item.DeveloperId == device.DeveloperId);
            await _notifications.ComplianceIssueAsync(developer, device.MachineName, issues);
        }
    }

    private async Task RemindOverdueAsync(DateTime now)
    {
        var nextReminder = now.AddDays(-Math.Max(1, _options.ReminderEveryDays));
        foreach (var developer in await UnfinishedAsync())
        {
            var dueAt = DueAt(developer);
            if (dueAt > now || developer.OverdueReminders >= _options.MaxReminders || developer.LastReminderAt > nextReminder)
            {
                continue;
            }

            await _notifications.OnboardingOverdueAsync(developer, dueAt, developer.OverdueReminders == 0);
            developer.OverdueReminders++;
            developer.LastReminderAt = now;
        }
    }

    private Task<List<Developer>> UnfinishedAsync() =>
        _developers.Query().Include(item => item.User).Include(item => item.DeveloperProjects).ThenInclude(item => item.Project)
            .Where(item => item.User.IsActive && item.OnboardingStatus != Developer.Completed
                && item.DeveloperProjects.Any(link => !link.Project.IsArchived))
            .ToListAsync();

    /// <summary>Counted from the latest active project assignment.</summary>
    private DateTime DueAt(Developer developer)
    {
        var assigned = developer.DeveloperProjects
            .Where(link => !link.Project.IsArchived)
            .Select(link => link.AssignedOn)
            .DefaultIfEmpty(developer.User.CreatedAt)
            .Max();
        return assigned.AddDays(Math.Max(1, _options.OverdueAfterDays));
    }

    public async Task<MonitoringDto> GetAsync()
    {
        var now = DateTime.UtcNow;
        var devices = await _devices.Query().AsNoTracking()
            .Include(device => device.Developer).ThenInclude(developer => developer.User)
            .Where(device => device.RevokedAt == null && device.ComplianceCheckedAt != null)
            .ToListAsync();
        var compliance = devices
            .Select(device => new ComplianceDto(device.DeviceId, device.MachineName, device.DeveloperId, device.Developer.FullName,
                device.Developer.User.Email, device.ComplianceCheckedAt, TextLines.Split(device.ComplianceIssues)))
            .OrderByDescending(item => item.Issues.Count).ThenBy(item => item.MachineName)
            .ToList();
        var overdue = (await UnfinishedAsync())
            .Select(developer => new OverdueDto(developer.DeveloperId, developer.FullName, developer.User.Email, developer.OnboardingStatus,
                DueAt(developer), developer.OverdueReminders, developer.LastReminderAt))
            .Where(item => item.DueAt <= now)
            .OrderBy(item => item.DueAt)
            .ToList();
        return new MonitoringDto(_options.ComplianceIntervalHours, _options.OverdueAfterDays, compliance, overdue,
            await _offboarding.GetAllAsync());
    }
}
