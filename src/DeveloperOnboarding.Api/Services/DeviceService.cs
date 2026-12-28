using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Pairing codes, device registration, heartbeats and revocation.</summary>
public class DeviceService
{
    public static readonly TimeSpan PairingCodeLifetime = TimeSpan.FromMinutes(10);
    private const string InvalidCode = "Pairing code is invalid or has expired. Generate a new code.";

    private readonly IRepository<PairingCode> _codes;
    private readonly IRepository<Device> _devices;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingPolicy _policy;
    private readonly OnboardingProgressService _progress;
    private readonly ILogger<DeviceService> _logger;
    private readonly NotificationService _notifications;

    public DeviceService(
        IRepository<PairingCode> codes,
        IRepository<Device> devices,
        IRepository<OnboardingTask> tasks,
        CurrentUser currentUser,
        IOptions<OnboardingPolicy> policy,
        OnboardingProgressService progress,
        NotificationService notifications,
        ILogger<DeviceService> logger)
    {
        _codes = codes;
        _devices = devices;
        _tasks = tasks;
        _currentUser = currentUser;
        _policy = policy.Value;
        _progress = progress;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task<PairingCodeResponse> CreatePairingCodeAsync()
    {
        var developerId = await _currentUser.RequireDeveloperIdAsync();
        var now = DateTime.UtcNow;

        var previous = await _codes.Query().Where(item => item.DeveloperId == developerId && item.UsedAt == null).ToListAsync();
        _codes.RemoveRange(previous);

        var code = SecretHasher.NewPairingCode();
        var expires = now.Add(PairingCodeLifetime);
        _codes.Add(new PairingCode { DeveloperId = developerId, CodeHash = SecretHasher.Hash(code), ExpiresAt = expires });
        await _codes.SaveAsync();
        return new PairingCodeResponse(code, expires);
    }

    public async Task<RegisterDeviceResponse> RegisterAsync(RegisterDeviceRequest request)
    {
        var hash = SecretHasher.Hash(request.PairingCode.Trim().Replace("-", string.Empty).ToUpperInvariant());
        var now = DateTime.UtcNow;
        var code = await _codes.Query()
            .Include(item => item.Developer).ThenInclude(item => item.User)
            .FirstOrDefaultAsync(item => item.CodeHash == hash && item.UsedAt == null && item.ExpiresAt > now);

        if (code is null || !code.Developer.User.IsActive)
        {
            _logger.LogWarning("Device registration rejected: invalid or expired pairing code from {Machine}", request.MachineName);
            throw AppException.BadRequest(InvalidCode);
        }

        var machineName = request.MachineName.Trim();
        var existing = await _devices.Query()
            .Where(item => item.DeveloperId == code.DeveloperId && item.RevokedAt == null && item.MachineName == machineName)
            .ToListAsync();
        if (existing.Count > 0 && !request.ReplaceExisting)
        {
            // The code stays usable so the agent can ask and try again.
            throw AppException.Conflict($"{machineName} is already paired with this account.");
        }

        // A single conditional update lets only one of several simultaneous requests use the code.
        var consumed = await _codes.Query()
            .Where(item => item.PairingCodeId == code.PairingCodeId && item.UsedAt == null && item.ExpiresAt > now)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.UsedAt, now));
        if (consumed != 1)
        {
            throw AppException.BadRequest(InvalidCode);
        }

        foreach (var old in existing)
        {
            await CloseAsync(old, "This computer was paired again.");
        }

        var deviceKey = SecretHasher.NewDeviceKey();
        var device = new Device
        {
            DeveloperId = code.DeveloperId,
            MachineName = machineName,
            OperatingSystem = request.OperatingSystem.Trim(),
            SecretHash = SecretHasher.Hash(deviceKey),
            Connection = new AgentConnection { AgentVersion = request.AgentVersion ?? string.Empty }
        };

        if (code.Developer.OnboardingStatus == Developer.Pending)
        {
            code.Developer.OnboardingStatus = Developer.InProgress;
        }

        _devices.Add(device);
        if (existing.Count > 0)
        {
            _notifications.DevicePairedAgain(code.Developer, device);
        }
        else
        {
            _notifications.DevicePaired(code.Developer, device);
        }
        await _devices.SaveAsync();
        _logger.LogInformation("Device {DeviceId} ({Machine}) registered for developer {DeveloperId}",
            device.DeviceId, device.MachineName, device.DeveloperId);
        return new RegisterDeviceResponse(device.DeviceId, deviceKey);
    }

    public async Task<HeartbeatResponse> HeartbeatAsync(int deviceId, HeartbeatRequest request)
    {
        var device = await _devices.Query().Include(item => item.Connection).FirstAsync(item => item.DeviceId == deviceId);
        var now = DateTime.UtcNow;
        device.Connection ??= new AgentConnection { ConnectedAt = now };
        if (now - device.Connection.LastHeartbeat > AgentConnection.HeartbeatTimeout)
        {
            device.Connection.ConnectedAt = now;
            _logger.LogInformation("Device {DeviceId} reconnected", deviceId);
        }

        device.Connection.LastHeartbeat = now;
        device.Connection.AgentVersion = request.AgentVersion ?? device.Connection.AgentVersion;
        // The agent scans after its current task, so a request waiting behind a long install does not expire.
        if (IsScanPending(device.ScanRequestedAt, now)
            && await _tasks.Query().AnyAsync(item => item.Plan.Scan.DeviceId == deviceId && item.Status == TaskStates.Running))
        {
            device.ScanRequestedAt = now;
        }
        await _devices.SaveAsync();
        return new HeartbeatResponse(IsScanPending(device.ScanRequestedAt, now));
    }

    private bool IsScanPending(DateTime? requestedAt, DateTime now) =>
        requestedAt is { } at && now - at < _policy.ScanRequestTimeout;

    public async Task<List<DeviceDto>> GetDevicesAsync()
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        var query = _devices.Query();
        if (developerId is not null)
        {
            query = query.Where(item => item.DeveloperId == developerId);
        }

        var now = DateTime.UtcNow;
        var cutoff = now - AgentConnection.HeartbeatTimeout;
        var rows = await query
            .OrderByDescending(item => item.RegisteredAt)
            .Select(item => new
            {
                Device = item,
                item.Developer.User.Email,
                Heartbeat = item.Connection != null ? item.Connection.LastHeartbeat : (DateTime?)null,
                Version = item.Connection != null ? item.Connection.AgentVersion : null,
                LastScan = item.EnvironmentScans.Max(scan => (DateTime?)scan.ScannedAt)
            })
            .ToListAsync();

        return rows.Select(row =>
        {
            var active = row.Device.RevokedAt is null;
            var pending = active && IsScanPending(row.Device.ScanRequestedAt, now);
            return new DeviceDto(
                row.Device.DeviceId,
                row.Device.DeveloperId,
                row.Email,
                row.Device.MachineName,
                row.Device.OperatingSystem,
                !active ? "Revoked" : row.Heartbeat >= cutoff ? "Connected" : "Disconnected",
                row.Device.RegisteredAt,
                row.Heartbeat,
                row.Version,
                pending,
                row.LastScan,
                active && row.Device.ScanRequestedAt is not null && !pending,
                row.LastScan is { } scanned && now - scanned > _policy.ScanMaxAge);
        }).ToList();
    }

    /// <summary>Revokes the device key. The agent must be paired again to reconnect.</summary>
    public async Task RevokeAsync(int deviceId)
    {
        var device = await RequireAccessAsync(deviceId);
        if (device.RevokedAt is not null)
        {
            throw AppException.Conflict("This device is already disconnected.");
        }

        await CloseAsync(device, "The computer was disconnected.");
        await (_currentUser.IsAdmin
            ? _notifications.DeviceDisconnectedByAdminAsync(device)
            : _notifications.DeviceDisconnectedAsync(device));
        await _devices.SaveAsync();
        await _progress.RefreshAsync(device.DeveloperId);
        _logger.LogInformation("Device {DeviceId} revoked by user {UserId}", deviceId, _currentUser.UserId);
    }

    private async Task CloseAsync(Device device, string note)
    {
        device.RevokedAt = DateTime.UtcNow;
        device.ScanRequestedAt = null;
        var openTasks = await _tasks.Query()
            .Where(item => item.Plan.Scan.DeviceId == device.DeviceId && TaskStates.Open.Contains(item.Status))
            .ToListAsync();
        openTasks.ForEach(item => item.Skip(note));
    }

    public async Task RequestScanAsync(int deviceId)
    {
        var device = await RequireAccessAsync(deviceId);
        if (device.RevokedAt is not null)
        {
            throw AppException.Conflict("This device was disconnected. Pair it again before scanning.");
        }

        var now = DateTime.UtcNow;
        var cutoff = now - AgentConnection.HeartbeatTimeout;
        if (!await _devices.Query().AnyAsync(item => item.DeviceId == deviceId && item.Connection != null && item.Connection.LastHeartbeat >= cutoff))
        {
            throw AppException.Conflict($"{device.MachineName} is offline. Start the Local Agent on it, then scan again.");
        }

        device.ScanRequestedAt = now;
        await _devices.SaveAsync();
    }

    /// <summary>Developers can only reach their own devices; admins can reach all.</summary>
    public async Task<Device> RequireAccessAsync(int deviceId)
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        return await _devices.Query().FirstOrDefaultAsync(item => item.DeviceId == deviceId
                && (developerId == null || item.DeveloperId == developerId))
            ?? throw AppException.NotFound("Device was not found.");
    }
}
