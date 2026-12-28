using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Scheduled checks, configurable under the "Monitoring" settings section.</summary>
public class MonitoringOptions
{
    public bool Enabled { get; set; } = true;
    public int CheckEveryMinutes { get; set; } = 15;
    public int ComplianceIntervalHours { get; set; } = 24;
    public int OverdueAfterDays { get; set; } = 7;
    public int ReminderEveryDays { get; set; } = 3;
    public int MaxReminders { get; set; } = 3;
}

/// <summary>Periodic compliance scans and reminders for overdue onboarding.</summary>
public class MonitoringService
{
    private readonly IRepository<Device> _devices;
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<SetupPlan> _plans;
    private readonly IRepository<ProjectRequirement> _requirements;
    private readonly OffboardingService _offboarding;
    private readonly NotificationService _notifications;
    private readonly MonitoringOptions _options;

    public MonitoringService(IRepository<Device> devices, IRepository<Developer> developers, IRepository<SetupPlan> plans,
        IRepository<ProjectRequirement> requirements, OffboardingService offboarding, NotificationService notifications,
        IOptions<MonitoringOptions> options)
    {
        _devices = devices;
        _developers = developers;
        _plans = plans;
        _requirements = requirements;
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
            device.ComplianceCheckedAt = null;
            device.ComplianceIssues = string.Empty;
            return;
        }

        var requirements = await _requirements.Query().AsNoTracking()
            .Include(item => item.Project)
            .Where(item => projectIds.Contains(item.ProjectId) && item.Category == ProjectRequirement.SoftwareCategory)
            .ToListAsync();
        var issues = requirements
            .Select(requirement => (requirement, item: PlanBuilder.Analyze(scan, [requirement]).Single()))
            .Where(pair => pair.item.Status is SoftwareStatuses.Missing or SoftwareStatuses.Outdated)
            .Select(pair => $"{pair.requirement.Project.Name}: {pair.item.Software} - {pair.item.Recommendation}")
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
        _developers.Query().Include(item => item.User)
            .Where(item => item.User.IsActive && item.OnboardingStatus != Developer.Completed
                && item.DeveloperProjects.Any(link => !link.Project.IsArchived))
            .ToListAsync();

    /// <summary>Counted from the start date, or from account creation when that is later.</summary>
    private DateTime DueAt(Developer developer)
    {
        var start = developer.StartDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) ?? developer.User.CreatedAt;
        var from = start > developer.User.CreatedAt ? start : developer.User.CreatedAt;
        return from.AddDays(Math.Max(1, _options.OverdueAfterDays));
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
                device.Developer.User.Email, device.ComplianceCheckedAt, OffboardingService.Lines(device.ComplianceIssues)))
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

public class MonitoringWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly MonitoringOptions _options;
    private readonly ILogger<MonitoringWorker> _logger;

    public MonitoringWorker(IServiceScopeFactory scopes, IOptions<MonitoringOptions> options, ILogger<MonitoringWorker> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _options.CheckEveryMinutes)));
        try
        {
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<MonitoringService>().RunAsync(DateTime.UtcNow);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(exception, "Scheduled monitoring failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The API is shutting down.
        }
    }
}
