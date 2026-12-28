using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class EnvironmentService
{
    private readonly IRepository<EnvironmentScan> _scans;
    private readonly IRepository<Device> _devices;
    private readonly IRepository<ProjectRequirement> _requirements;
    private readonly DeviceService _deviceService;
    private readonly MonitoringService _monitoring;
    private readonly ILogger<EnvironmentService> _logger;

    public EnvironmentService(
        IRepository<EnvironmentScan> scans,
        IRepository<Device> devices,
        IRepository<ProjectRequirement> requirements,
        DeviceService deviceService,
        MonitoringService monitoring,
        ILogger<EnvironmentService> logger)
    {
        _monitoring = monitoring;
        _scans = scans;
        _devices = devices;
        _requirements = requirements;
        _deviceService = deviceService;
        _logger = logger;
    }

    public async Task<ScanUploadResponse> SaveScanAsync(int deviceId, ScanUploadRequest request)
    {
        var device = await _devices.Query()
            .Include(item => item.Developer).ThenInclude(item => item.DeveloperProjects)
            .FirstAsync(item => item.DeviceId == deviceId);
        var projectIds = device.Developer.DeveloperProjects.Select(item => item.ProjectId).ToList();
        var requirements = await _requirements.Query()
            .Where(item => projectIds.Contains(item.ProjectId) && item.Category == ProjectRequirement.SoftwareCategory)
            .ToListAsync();

        var scan = new EnvironmentScan
        {
            DeviceId = deviceId,
            MachineName = request.MachineName,
            OperatingSystem = request.OsInfo
        };

        var seen = new HashSet<(string, string)>();
        foreach (var item in request.Software.Where(item => item?.Key is not null && item.Name is not null))
        {
            var key = item.Key.ToLowerInvariant();
            var version = item.Unknown ? null : VersionRules.ExtractVersion(item.Version);
            if (!seen.Add((key, version ?? string.Empty)))
            {
                continue;
            }

            scan.InstalledSoftware.Add(new InstalledSoftware
            {
                SoftwareKey = key,
                Name = item.Name,
                Version = version ?? string.Empty,
                Status = item.Unknown ? SoftwareStatuses.Unknown : version is null ? SoftwareStatuses.Missing : SoftwareStatuses.Installed
            });
        }

        MarkRequirementGaps(scan, requirements);
        device.ScanRequestedAt = null;
        await _monitoring.EvaluateAsync(device, scan);
        _scans.Add(scan);
        await _scans.SaveAsync();
        _logger.LogInformation("Scan {ScanId} stored for device {DeviceId} with {Count} entries",
            scan.ScanId, deviceId, scan.InstalledSoftware.Count);
        return new ScanUploadResponse(scan.ScanId);
    }

    public async Task<ScanDto> GetLatestAsync(int deviceId)
    {
        await _deviceService.RequireAccessAsync(deviceId);
        var scan = await LatestScanAsync(deviceId)
            ?? throw AppException.NotFound("This device has not been scanned yet.");
        return ToDto(scan);
    }

    public async Task<List<ScanSummaryDto>> GetHistoryAsync(int deviceId)
    {
        await _deviceService.RequireAccessAsync(deviceId);
        return await _scans.Query()
            .Where(item => item.DeviceId == deviceId)
            .OrderByDescending(item => item.ScannedAt)
            .Take(50)
            .Select(item => new ScanSummaryDto(item.ScanId, item.ScannedAt, item.OperatingSystem, item.InstalledSoftware.Count))
            .ToListAsync();
    }

    public Task<EnvironmentScan?> LatestScanAsync(int deviceId) =>
        _scans.Query()
            .Include(item => item.InstalledSoftware)
            .Where(item => item.DeviceId == deviceId)
            .OrderByDescending(item => item.ScannedAt)
            .ThenByDescending(item => item.ScanId)
            .FirstOrDefaultAsync();

    /// <summary>Flags versions that do not satisfy any assigned requirement, and adds missing rows.</summary>
    private static void MarkRequirementGaps(EnvironmentScan scan, List<ProjectRequirement> requirements)
    {
        foreach (var requirement in requirements)
        {
            var found = scan.InstalledSoftware.Where(item => item.SoftwareKey == requirement.SoftwareKey).ToList();
            if (found.Count == 0)
            {
                scan.InstalledSoftware.Add(new InstalledSoftware
                {
                    SoftwareKey = requirement.SoftwareKey,
                    Name = requirement.SoftwareName,
                    Status = SoftwareStatuses.Missing
                });
                continue;
            }

            var installed = found.Where(item => item.Version.Length > 0).ToList();
            var satisfied = installed.Any(item => VersionRules.IsSatisfied(item.Version, requirement.RequiredVersion, requirement.VersionRule));
            if (!satisfied)
            {
                installed.ForEach(item => item.Status = SoftwareStatuses.Outdated);
            }
        }
    }

    private static ScanDto ToDto(EnvironmentScan scan) =>
        new(scan.ScanId, scan.DeviceId, scan.ScannedAt, scan.MachineName, scan.OperatingSystem,
            scan.InstalledSoftware
                .OrderBy(item => item.Name)
                .ThenBy(item => item.Version)
                .Select(item => new InstalledSoftwareDto(item.SoftwareKey, item.Name, item.Version, item.Status))
                .ToList());
}
