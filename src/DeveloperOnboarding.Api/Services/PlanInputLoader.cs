using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

public record PlanInput(Device Device, Project Project, EnvironmentScan Scan);

/// <summary>Loads the device, project and recent scan that an analysis or plan is built from.</summary>
public class PlanInputLoader
{
    private readonly IRepository<Project> _projects;
    private readonly IRepository<Developer> _developers;
    private readonly DeviceService _devices;
    private readonly EnvironmentService _environment;
    private readonly OnboardingPolicy _policy;

    public PlanInputLoader(IRepository<Project> projects, IRepository<Developer> developers, DeviceService devices,
        EnvironmentService environment, IOptions<OnboardingPolicy> policy)
    {
        _projects = projects;
        _developers = developers;
        _devices = devices;
        _environment = environment;
        _policy = policy.Value;
    }

    public async Task<PlanInput> LoadAsync(int deviceId, int projectId)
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

        return new PlanInput(device, project, scan);
    }

    public Task<GitIdentity> LoadGitIdentityAsync(int developerId) =>
        _developers.Query()
            .Where(developer => developer.DeveloperId == developerId)
            .Select(developer => new GitIdentity(developer.FullName, developer.User.Email))
            .FirstAsync();

    public Task<Project?> LoadProjectAsync(int projectId, int developerId) =>
        _projects.Query()
            .AsNoTracking()
            .Include(project => project.Requirements)
            .Include(project => project.Repositories)
            .Include(project => project.EnvironmentVariables)
            .AsSplitQuery()
            .FirstOrDefaultAsync(project => project.ProjectId == projectId && !project.IsArchived
                && project.DeveloperProjects.Any(link => link.DeveloperId == developerId));
}
