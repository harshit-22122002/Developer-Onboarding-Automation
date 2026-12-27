using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Pairing codes, device registration, heartbeats and revocation.</summary>
public class DeviceService
{
    public static readonly TimeSpan PairingCodeLifetime = TimeSpan.FromMinutes(10);

    private readonly IRepository<PairingCode> _codes;
    private readonly IRepository<Device> _devices;
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly CurrentUser _currentUser;
    private readonly ILogger<DeviceService> _logger;

    public DeviceService(
        IRepository<PairingCode> codes,
        IRepository<Device> devices,
        IRepository<Developer> developers,
        IRepository<OnboardingTask> tasks,
        CurrentUser currentUser,
        ILogger<DeviceService> logger)
    {
        _codes = codes;
        _devices = devices;
        _developers = developers;
        _tasks = tasks;
        _currentUser = currentUser;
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
            throw AppException.BadRequest("Pairing code is invalid or has expired. Generate a new code.");
        }

        var deviceKey = SecretHasher.NewDeviceKey();
        var device = new Device
        {
            DeveloperId = code.DeveloperId,
            MachineName = request.MachineName.Trim(),
            OperatingSystem = request.OperatingSystem.Trim(),
            SecretHash = SecretHasher.Hash(deviceKey),
            Connection = new AgentConnection { AgentVersion = request.AgentVersion ?? string.Empty }
        };

        code.UsedAt = now;
        if (code.Developer.OnboardingStatus == Developer.Pending)
        {
            code.Developer.OnboardingStatus = Developer.InProgress;
        }

        _devices.Add(device);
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
        await _devices.SaveAsync();
        return new HeartbeatResponse(device.ScanRequestedAt is not null);
    }

    public async Task<List<DeviceDto>> GetDevicesAsync()
    {
        var developerId = await _currentUser.DeveloperScopeAsync();
        var query = _devices.Query();
        if (developerId is not null)
        {
            query = query.Where(item => item.DeveloperId == developerId);
        }

        var cutoff = DateTime.UtcNow - AgentConnection.HeartbeatTimeout;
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

        return rows.Select(row => new DeviceDto(
            row.Device.DeviceId,
            row.Device.DeveloperId,
            row.Email,
            row.Device.MachineName,
            row.Device.OperatingSystem,
            row.Device.RevokedAt is not null ? "Revoked" : row.Heartbeat >= cutoff ? "Connected" : "Disconnected",
            row.Device.RegisteredAt,
            row.Heartbeat,
            row.Version,
            row.Device.ScanRequestedAt is not null,
            row.LastScan)).ToList();
    }

    /// <summary>Revokes the device key. The agent must be paired again to reconnect.</summary>
    public async Task RevokeAsync(int deviceId)
    {
        var device = await RequireAccessAsync(deviceId);
        device.RevokedAt = DateTime.UtcNow;
        var openTasks = await _tasks.Query()
            .Where(item => item.Plan.Scan.DeviceId == deviceId && TaskStates.Open.Contains(item.Status))
            .ToListAsync();
        openTasks.ForEach(item => item.Status = TaskStates.Skipped);
        await _devices.SaveAsync();
        _logger.LogInformation("Device {DeviceId} revoked by user {UserId}", deviceId, _currentUser.UserId);
    }

    public async Task RequestScanAsync(int deviceId)
    {
        var device = await RequireAccessAsync(deviceId);
        if (device.RevokedAt is not null)
        {
            throw AppException.Conflict("This device was disconnected. Pair it again before scanning.");
        }

        device.ScanRequestedAt = DateTime.UtcNow;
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
