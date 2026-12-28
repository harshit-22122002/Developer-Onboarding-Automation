using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class DeveloperService
{
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<User> _users;
    private readonly IRepository<Role> _roles;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<Device> _devices;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly ProjectChangeService _changes;
    private readonly ILogger<DeveloperService> _logger;
    private readonly PasswordHasher<User> _passwordHasher = new();

    public DeveloperService(
        IRepository<Developer> developers,
        IRepository<User> users,
        IRepository<Role> roles,
        IRepository<Project> projects,
        IRepository<Device> devices,
        IRepository<OnboardingTask> tasks,
        ProjectChangeService changes,
        ILogger<DeveloperService> logger)
    {
        _changes = changes;
        _developers = developers;
        _users = users;
        _roles = roles;
        _projects = projects;
        _devices = devices;
        _tasks = tasks;
        _logger = logger;
    }

    public Task<List<DeveloperDto>> GetAllAsync() => ProjectToDtoAsync(_developers.Query());

    public async Task<DeveloperDto> GetAsync(int developerId) =>
        (await ProjectToDtoAsync(_developers.Query().Where(item => item.DeveloperId == developerId))).FirstOrDefault()
        ?? throw AppException.NotFound("Developer was not found.");

    /// <summary>Creates the login and developer profile. Used by self-registration and by admins.</summary>
    public async Task<User> CreateAccountAsync(
        string email, string password, string? fullName, string? employeeCode, IReadOnlyCollection<int>? projectIds = null)
    {
        PasswordPolicy.Ensure(password);
        var normalized = email.Trim().ToLowerInvariant();
        if (await _users.Query().AnyAsync(item => item.Email == normalized))
        {
            throw AppException.Taken("email", "Email is already registered.");
        }

        var code = await ResolveEmployeeCodeAsync(employeeCode?.Trim());
        var role = await _roles.Query().FirstAsync(item => item.RoleName == RoleNames.Developer);
        var user = new User { Email = normalized, Role = role, IsActive = true };
        user.PasswordHash = _passwordHasher.HashPassword(user, password);
        user.Developer = new Developer
        {
            FullName = fullName?.Trim() ?? string.Empty,
            EmployeeCode = code,
            DeveloperProjects = (projectIds ?? Array.Empty<int>())
                .Select(projectId => new DeveloperProject { ProjectId = projectId })
                .ToList()
        };

        // One save keeps the login, the developer profile and the project assignments together.
        _users.Add(user);
        await _users.SaveAsync();
        _logger.LogInformation("Developer account {DeveloperId} created", user.Developer.DeveloperId);
        return user;
    }

    private async Task<string> ResolveEmployeeCodeAsync(string? requestedCode)
    {
        if (!string.IsNullOrEmpty(requestedCode))
        {
            if (await EmployeeCodeExistsAsync(requestedCode))
            {
                throw AppException.Taken("employeeCode", "Employee code is already in use.");
            }

            return requestedCode;
        }

        string generated;
        do
        {
            generated = $"DEV-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        }
        while (await EmployeeCodeExistsAsync(generated));

        return generated;
    }

    private Task<bool> EmployeeCodeExistsAsync(string code) =>
        _developers.Query().AnyAsync(item => item.EmployeeCode == code);

    public async Task<DeveloperDto> CreateAsync(CreateDeveloperRequest request)
    {
        var projectIds = (request.ProjectIds ?? new List<int>()).Distinct().ToList();
        if (await _projects.Query().CountAsync(item => projectIds.Contains(item.ProjectId) && !item.IsArchived) != projectIds.Count)
        {
            throw AppException.Invalid("projectIds", "One or more projects do not exist.");
        }

        var user = await CreateAccountAsync(request.Email, request.Password, request.FullName, request.EmployeeCode, projectIds);
        return await GetAsync(user.Developer!.DeveloperId) with { Warnings = await _changes.ConflictsAsync(projectIds) };
    }

    public async Task<DeveloperDto> UpdateAsync(int developerId, UpdateDeveloperRequest request)
    {
        var developer = await FindAsync(developerId);
        var email = request.Email.Trim().ToLowerInvariant();
        var code = request.EmployeeCode.Trim();

        var revision = Revisions.Next(developer.Revision, request.Revision, "developer");
        if (await _users.Query().AnyAsync(item => item.Email == email && item.UserId != developer.UserId))
        {
            throw AppException.Taken("email", "Email is already registered.");
        }

        if (await _developers.Query().AnyAsync(item => item.EmployeeCode == code && item.DeveloperId != developerId))
        {
            throw AppException.Taken("employeeCode", "Employee code is already in use.");
        }

        if (!string.IsNullOrEmpty(request.NewPassword))
        {
            PasswordPolicy.Ensure(request.NewPassword, "newPassword");
        }

        var deactivating = developer.User.IsActive && !request.IsActive;
        if (developer.User.Email != email || deactivating || !string.IsNullOrEmpty(request.NewPassword))
        {
            developer.User.SessionVersion++;
        }

        developer.User.Email = email;
        developer.FullName = request.FullName?.Trim() ?? string.Empty;
        developer.EmployeeCode = code;
        developer.User.IsActive = request.IsActive;
        developer.Revision = revision;
        if (!string.IsNullOrEmpty(request.NewPassword))
        {
            developer.User.PasswordHash = _passwordHasher.HashPassword(developer.User, request.NewPassword);
            developer.User.FailedLoginCount = 0;
            developer.User.LockedUntil = null;
        }

        if (deactivating)
        {
            await CloseAccessAsync(developerId);
        }

        await _developers.SaveAsync();
        return await GetAsync(developerId);
    }

    /// <summary>Revokes the developer's devices and closes their open tasks.</summary>
    private async Task CloseAccessAsync(int developerId)
    {
        var devices = await _devices.Query().Where(item => item.DeveloperId == developerId && item.RevokedAt == null).ToListAsync();
        devices.ForEach(item => item.RevokedAt = DateTime.UtcNow);
        var openTasks = await _tasks.Query()
            .Where(item => item.Plan.DeveloperId == developerId && TaskStates.Open.Contains(item.Status))
            .ToListAsync();
        openTasks.ForEach(item => item.Skip("The developer account was deactivated."));
    }

    /// <summary>Removes the account, or deactivates it when audit history must be kept.</summary>
    public async Task<string> DeleteAsync(int developerId)
    {
        var developer = await FindAsync(developerId);
        var hasHistory = await _developers.Query()
            .AnyAsync(item => item.DeveloperId == developerId && (item.AIPlans.Any() || item.Devices.Any()));

        if (hasHistory)
        {
            developer.User.IsActive = false;
            developer.User.SessionVersion++;
            developer.Revision++;
            await CloseAccessAsync(developerId);
            await _developers.SaveAsync();
            _logger.LogInformation("Developer {DeveloperId} deactivated and devices revoked", developerId);
            return "Developer has onboarding history, so the account was deactivated and its devices were revoked.";
        }

        _users.Remove(developer.User);
        await _users.SaveAsync();
        _logger.LogInformation("Developer {DeveloperId} deleted", developerId);
        return "Developer deleted.";
    }

    private async Task<Developer> FindAsync(int developerId) =>
        await _developers.Query().Include(item => item.User).FirstOrDefaultAsync(item => item.DeveloperId == developerId)
        ?? throw AppException.NotFound("Developer was not found.");

    private async Task<List<DeveloperDto>> ProjectToDtoAsync(IQueryable<Developer> query)
    {
        var cutoff = DateTime.UtcNow - AgentConnection.HeartbeatTimeout;
        var rows = await query
            .OrderBy(item => item.EmployeeCode)
            .Select(item => new
            {
                item.DeveloperId,
                item.User.Email,
                item.FullName,
                item.EmployeeCode,
                item.OnboardingStatus,
                item.User.IsActive,
                item.Revision,
                Connected = item.Devices.Count(device => device.RevokedAt == null && device.Connection != null && device.Connection.LastHeartbeat >= cutoff),
                Devices = item.Devices.Count(device => device.RevokedAt == null),
                Projects = item.DeveloperProjects
                    .Where(link => !link.Project.IsArchived)
                    .Select(link => new ProjectRef(link.ProjectId, link.Project.Name))
                    .ToList()
            })
            .ToListAsync();

        var ids = rows.Select(item => item.DeveloperId).ToList();
        var counts = await _tasks.Query()
            .Where(task => ids.Contains(task.Plan.DeveloperId) && task.Plan.Status == AIPlan.Active)
            .GroupBy(task => task.Plan.DeveloperId)
            .Select(group => new
            {
                DeveloperId = group.Key,
                Total = group.Count(),
                Completed = group.Count(task => task.Status == TaskStates.Completed)
            })
            .ToDictionaryAsync(item => item.DeveloperId);

        return rows.Select(item => new DeveloperDto(
            item.DeveloperId, item.Email, item.FullName, item.EmployeeCode, item.OnboardingStatus, item.IsActive,
            item.Connected, item.Devices,
            counts.TryGetValue(item.DeveloperId, out var count) ? count.Completed : 0,
            count?.Total ?? 0,
            item.Projects,
            item.Revision)).ToList();
    }
}
