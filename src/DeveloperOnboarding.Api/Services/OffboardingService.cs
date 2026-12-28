using System.Text.Json;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Removes project secrets from a departing developer's computers and tracks rotation of shared secrets.</summary>
public class OffboardingService
{
    private readonly IRepository<Offboarding> _offboardings;
    private readonly IRepository<DeviceCleanup> _cleanups;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IRepository<Device> _devices;
    private readonly IRepository<EnvironmentVariable> _variables;
    private readonly NotificationService _notifications;
    private readonly CurrentUser _currentUser;

    public OffboardingService(IRepository<Offboarding> offboardings, IRepository<DeviceCleanup> cleanups, IRepository<OnboardingTask> tasks,
        IRepository<Device> devices, IRepository<EnvironmentVariable> variables, NotificationService notifications, CurrentUser currentUser)
    {
        _offboardings = offboardings;
        _cleanups = cleanups;
        _tasks = tasks;
        _devices = devices;
        _variables = variables;
        _notifications = notifications;
        _currentUser = currentUser;
    }

    /// <summary>Queues cleanup before the developer's devices are revoked. Saved with the caller's change.</summary>
    public async Task StartAsync(Developer developer)
    {
        var written = await _tasks.Query()
            .Where(task => task.Plan.DeveloperId == developer.DeveloperId && task.ActionType == TaskActions.WriteEnvFile
                && !task.RemoveManagedVariables && (task.Status == TaskStates.Completed || task.Status == TaskStates.Running))
            .Select(task => new
            {
                task.Plan.Scan.Device.MachineName,
                task.Plan.ProjectId,
                ProjectName = task.Plan.Project.Name,
                task.Plan.Project.FolderName,
                task.RepositoryFolder
            })
            .ToListAsync();
        if (written.Count == 0)
        {
            return;
        }

        var secrets = await DescribeSecretsAsync(developer.DeveloperId, written.Select(item => item.ProjectId).Distinct().ToList());
        var devices = await _devices.Query().Where(device => device.DeveloperId == developer.DeveloperId).ToListAsync();
        var offboarding = new Offboarding { DeveloperId = developer.DeveloperId, SecretsToRotate = string.Join('\n', secrets) };

        // A computer paired again keeps the files written under its earlier pairing.
        foreach (var machine in written.GroupBy(item => item.MachineName, StringComparer.OrdinalIgnoreCase))
        {
            var device = devices.Where(item => string.Equals(item.MachineName, machine.Key, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.RevokedAt is null ? 0 : 1).ThenByDescending(item => item.RegisteredAt).First();
            var folders = machine
                .Select(item => new CleanupFolder(
                    string.IsNullOrEmpty(item.FolderName) ? InputRules.ToFolderName(item.ProjectName) : item.FolderName, item.RepositoryFolder))
                .Distinct()
                .ToList();
            var cleanup = new DeviceCleanup { DeviceId = device.DeviceId, Folders = JsonSerializer.Serialize(folders) };
            if (device.RevokedAt is not null)
            {
                cleanup.Finish(DeviceCleanup.Unreachable, "This computer was disconnected earlier, so its .env files must be removed by hand.");
            }

            offboarding.Cleanups.Add(cleanup);
        }

        _offboardings.Add(offboarding);
        await _notifications.OffboardingStartedAsync(developer, secrets);
    }

    /// <summary>Stops pending cleanup when the developer is reactivated.</summary>
    public async Task CancelAsync(int developerId)
    {
        var pending = await _cleanups.Query()
            .Where(item => item.Offboarding.DeveloperId == developerId && item.Status == DeviceCleanup.Pending)
            .ToListAsync();
        pending.ForEach(item => item.Finish(DeviceCleanup.Cancelled, "The developer was reactivated."));
    }

    public async Task<List<OffboardingDto>> GetAllAsync()
    {
        var query = _offboardings.Query().AsNoTracking()
            .Include(item => item.Developer).ThenInclude(item => item.User)
            .Include(item => item.Cleanups).ThenInclude(item => item.Device)
            .AsSplitQuery();
        var recent = await query.OrderByDescending(item => item.StartedAt).Take(100).ToListAsync();
        var unrotated = await query.Where(item => item.SecretsRotatedAt == null && item.SecretsToRotate != string.Empty).ToListAsync();
        var rows = recent.Concat(unrotated).DistinctBy(item => item.OffboardingId)
            .OrderByDescending(item => item.StartedAt)
            .ToList();
        return rows.Select(item => new OffboardingDto(item.OffboardingId, item.DeveloperId, item.Developer.FullName, item.Developer.User.Email,
            item.StartedAt, TextLines.Split(item.SecretsToRotate), item.SecretsRotatedAt, item.SecretsRotatedBy,
            item.Cleanups.Select(cleanup => new DeviceCleanupDto(cleanup.DeviceId, cleanup.Device.MachineName, cleanup.Status,
                cleanup.RemovedVariables, cleanup.Note, cleanup.FinishedAt)).ToList())).ToList();
    }

    public async Task MarkSecretsRotatedAsync(int offboardingId)
    {
        var offboarding = await _offboardings.Query().FirstOrDefaultAsync(item => item.OffboardingId == offboardingId)
            ?? throw AppException.NotFound("Offboarding was not found.");
        if (offboarding.SecretsRotatedAt is not null)
        {
            throw AppException.Conflict("These secrets were already marked as rotated.");
        }

        offboarding.SecretsRotatedAt = DateTime.UtcNow;
        offboarding.SecretsRotatedBy = _currentUser.Email;
        await _offboardings.SaveAsync();
    }

    /// <summary>The only request a revoked device may still make.</summary>
    public async Task<CleanupRequest> GetCleanupAsync(string? deviceId, string? deviceKey)
    {
        var cleanup = await FindPendingAsync(deviceId, deviceKey);
        return new CleanupRequest(JsonSerializer.Deserialize<List<CleanupFolder>>(cleanup.Folders) ?? new());
    }

    public async Task FinishCleanupAsync(string? deviceId, string? deviceKey, CleanupResult result)
    {
        var cleanup = await FindPendingAsync(deviceId, deviceKey);
        cleanup.RemovedVariables = result.RemovedVariables;
        if (result.Succeeded)
        {
            cleanup.Finish(DeviceCleanup.Completed, result.Note);
        }
        else
        {
            cleanup.Note = result.Note is { Length: > 400 } ? result.Note[..400] : result.Note;
        }

        await _cleanups.SaveAsync();
    }

    private async Task<DeviceCleanup> FindPendingAsync(string? deviceId, string? deviceKey)
    {
        var cleanup = int.TryParse(deviceId, out var id) && !string.IsNullOrEmpty(deviceKey)
            ? await _cleanups.Query().Include(item => item.Device)
                .FirstOrDefaultAsync(item => item.DeviceId == id && item.Status == DeviceCleanup.Pending && item.Device.RevokedAt != null)
            : null;
        return cleanup is not null && SecretHasher.Matches(deviceKey!, cleanup.Device.SecretHash)
            ? cleanup
            : throw AppException.Unauthorized("No cleanup is waiting for this device.");
    }

    private async Task<List<string>> DescribeSecretsAsync(int developerId, List<int> projectIds)
    {
        var dispatched = await _tasks.Query()
            .Where(task => task.Plan.DeveloperId == developerId && task.ActionType == TaskActions.WriteEnvFile
                && !task.RemoveManagedVariables && task.DispatchedVariableNames != null && task.DispatchedVariableNames != string.Empty)
            .Select(task => new { Project = task.Plan.Project.Name, Names = task.DispatchedVariableNames! })
            .ToListAsync();
        var recorded = dispatched
            .SelectMany(item => TextLines.Split(item.Names).Select(name => (item.Project, Name: name)))
            .ToList();
        if (recorded.Count == 0)
        {
            recorded = (await _variables.Query()
                .Where(item => projectIds.Contains(item.ProjectId))
                .Select(item => new { Project = item.Project.Name, item.Name })
                .ToListAsync())
                .Select(item => (item.Project, item.Name))
                .ToList();
        }

        return recorded.GroupBy(item => item.Project).OrderBy(group => group.Key)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))}")
            .ToList();
    }
}
