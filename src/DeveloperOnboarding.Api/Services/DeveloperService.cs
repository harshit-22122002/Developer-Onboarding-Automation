using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services.Notifications;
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
    private readonly NotificationService _notifications;
    private readonly AccountLinkService _links;
    private readonly OffboardingService _offboarding;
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
        NotificationService notifications,
        AccountLinkService links,
        OffboardingService offboarding,
        ILogger<DeveloperService> logger)
    {
        _offboarding = offboarding;
        _developers = developers;
        _users = users;
        _roles = roles;
        _projects = projects;
        _devices = devices;
        _tasks = tasks;
        _changes = changes;
        _notifications = notifications;
        _links = links;
        _logger = logger;
    }

    public Task<List<DeveloperDto>> GetAllAsync() => ProjectToDtoAsync(_developers.Query());

    public async Task<DeveloperDto> GetAsync(int developerId) =>
        (await ProjectToDtoAsync(_developers.Query().Where(developer => developer.DeveloperId == developerId))).FirstOrDefault()
        ?? throw AppException.NotFound("Developer was not found.");

    public async Task<User> RegisterAsync(RegisterRequest request)
    {
        var user = await CreateAccountAsync(request.Email, request.Password, request.FullName, null);
        if (_links.RequiresEmailVerification)
        {
            _links.EnsureCanSendLinks();
            user.EmailVerified = false;
            await _links.IssueAsync(user, AccountToken.EmailVerification);
        }

        await _notifications.DeveloperRegisteredAsync(user);
        return await SaveAccountAsync(user);
    }

    public async Task<DeveloperDto> CreateAsync(CreateDeveloperRequest request)
    {
        DeveloperProfile.EnsureComplete(request);
        var projectIds = (request.ProjectIds ?? new List<int>()).Distinct().ToList();
        if (await _projects.Query().CountAsync(project => projectIds.Contains(project.ProjectId) && !project.IsArchived) != projectIds.Count)
        {
            throw AppException.Invalid("projectIds", "One or more projects do not exist.");
        }

        var user = await CreateAccountAsync(request.Email, ChooseInitialPassword(request), request.FullName, request.EmployeeCode);
        var developer = user.Developer!;
        developer.DeveloperProjects = projectIds.Select(projectId => new DeveloperProject { ProjectId = projectId }).ToList();
        DeveloperProfile.Apply(developer, request, user.Email);
        if (request.SendInvitation)
        {
            user.InvitationPending = true;
            await _links.IssueAsync(user, AccountToken.Invitation);
        }
        else
        {
            user.MustChangePassword = _links.RequiresPasswordChange;
        }

        await _notifications.DeveloperCreatedAsync(user, projectIds);
        await SaveAccountAsync(user);
        return await GetAsync(developer.DeveloperId) with { Warnings = await _changes.ConflictsAsync(projectIds) };
    }

    private string ChooseInitialPassword(CreateDeveloperRequest request)
    {
        if (request.SendInvitation)
        {
            _links.EnsureCanSendLinks();
            // Nobody knows this password; the developer chooses their own through the invitation.
            return PasswordPolicy.UnusablePassword();
        }

        return string.IsNullOrEmpty(request.Password) ? throw AppException.Invalid("password", "Enter a password.") : request.Password;
    }

    private async Task<User> CreateAccountAsync(string email, string password, string? fullName, string? employeeCode)
    {
        PasswordPolicy.Ensure(password);
        var normalized = NormalizeEmail(email);
        await EnsureEmailIsFreeAsync(normalized, 0);
        var code = await ResolveEmployeeCodeAsync(employeeCode?.Trim());
        var role = await _roles.Query().FirstAsync(item => item.RoleName == RoleNames.Developer);
        var user = new User { Email = normalized, Role = role, IsActive = true };
        user.PasswordHash = _passwordHasher.HashPassword(user, password);
        user.Developer = new Developer { FullName = fullName?.Trim() ?? string.Empty, EmployeeCode = code };
        return user;
    }

    /// <summary>One save keeps the login, the developer profile, the project assignments and the welcome email together.</summary>
    private async Task<User> SaveAccountAsync(User user)
    {
        _users.Add(user);
        await _users.SaveAsync();
        _logger.LogInformation("Developer account {DeveloperId} created", user.Developer!.DeveloperId);
        return user;
    }

    private async Task<string> ResolveEmployeeCodeAsync(string? requestedCode)
    {
        if (!string.IsNullOrEmpty(requestedCode))
        {
            await EnsureEmployeeCodeIsFreeAsync(requestedCode, 0);
            return requestedCode;
        }

        string generated;
        do
        {
            generated = $"DEV-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        }
        while (await EmployeeCodeExistsAsync(generated, 0));

        return generated;
    }

    private Task<bool> EmployeeCodeExistsAsync(string code, int exceptDeveloperId) =>
        _developers.Query().AnyAsync(developer => developer.EmployeeCode == code && developer.DeveloperId != exceptDeveloperId);

    private async Task EnsureEmployeeCodeIsFreeAsync(string code, int exceptDeveloperId)
    {
        if (await EmployeeCodeExistsAsync(code, exceptDeveloperId))
        {
            throw AppException.Taken("employeeCode", "Employee code is already in use.");
        }
    }

    private async Task EnsureEmailIsFreeAsync(string email, int exceptUserId)
    {
        if (await _users.Query().AnyAsync(user => user.Email == email && user.UserId != exceptUserId))
        {
            throw AppException.Taken("email", "Email is already registered.");
        }
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public async Task<DeveloperDto> UpdateAsync(int developerId, UpdateDeveloperRequest request)
    {
        var developer = await FindAsync(developerId);
        var email = NormalizeEmail(request.Email);
        var code = request.EmployeeCode.Trim();
        var revision = Revisions.Next(developer.Revision, request.Revision, "developer");
        if (email != developer.User.Email && !ValidEmailAttribute.IsValidAddress(email))
        {
            throw AppException.Invalid("email", "Enter a valid email address, such as name@company.com.");
        }

        await EnsureEmailIsFreeAsync(email, developer.UserId);
        await EnsureEmployeeCodeIsFreeAsync(code, developerId);
        if (!string.IsNullOrEmpty(request.NewPassword))
        {
            PasswordPolicy.Ensure(request.NewPassword, "newPassword");
        }

        DeveloperProfile.EnsureKept(developer, request);
        var previousEmail = developer.User.Email;
        var previousManager = developer.ManagerEmail;
        var wasActive = developer.User.IsActive;

        DeveloperProfile.Apply(developer, request, email, creating: false);
        if (request.FullName is not null)
        {
            var fullName = request.FullName.Trim();
            if (fullName != developer.FullName && !new PersonNameAttribute().IsValid(fullName))
            {
                throw AppException.Invalid("fullName", "Full name can contain only letters, spaces, apostrophes, hyphens and full stops.");
            }

            developer.FullName = fullName;
        }

        developer.EmployeeCode = code;
        developer.Revision = revision;
        var deactivating = wasActive && !request.IsActive;
        UpdateCredentials(developer.User, email, request, deactivating);
        await RefreshLinksAsync(developer.User, previousEmail, request);
        await ApplyStatusAsync(developer, request.IsActive, deactivating);
        NotifyChanges(developer, previousEmail, previousManager, wasActive, request);

        await _developers.SaveAsync();
        return await GetAsync(developerId);
    }

    private void UpdateCredentials(User user, string email, UpdateDeveloperRequest request, bool deactivating)
    {
        var resetsPassword = !string.IsNullOrEmpty(request.NewPassword);
        if (user.Email != email || deactivating || resetsPassword)
        {
            user.SessionVersion++;
        }

        user.Email = email;
        if (resetsPassword)
        {
            user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword!);
            user.FailedLoginCount = 0;
            user.LockedUntil = null;
            user.MustChangePassword = _links.RequiresPasswordChange;
            user.InvitationPending = false;
            user.EmailVerified = true;
        }
    }

    private async Task RefreshLinksAsync(User user, string previousEmail, UpdateDeveloperRequest request)
    {
        var emailChanged = previousEmail != user.Email;
        if (!emailChanged && string.IsNullOrEmpty(request.NewPassword) && request.IsActive)
        {
            return;
        }

        await _links.CancelAllAsync(user.UserId);
        if (!emailChanged || !request.IsActive || !_links.CanSendLinks)
        {
            return;
        }

        if (user.InvitationPending)
        {
            await _links.IssueAsync(user, AccountToken.Invitation);
        }
        else if (!user.EmailVerified)
        {
            await _links.IssueAsync(user, AccountToken.EmailVerification);
        }
    }

    private async Task ApplyStatusAsync(Developer developer, bool active, bool deactivating)
    {
        var wasActive = developer.User.IsActive;
        developer.User.IsActive = active;
        if (deactivating)
        {
            await _offboarding.StartAsync(developer);
            await CloseAccessAsync(developer.DeveloperId);
        }
        else if (!wasActive && active)
        {
            await _offboarding.CancelAsync(developer.DeveloperId);
        }
    }

    private void NotifyChanges(Developer developer, string previousEmail, string previousManager, bool wasActive,
        UpdateDeveloperRequest request)
    {
        var email = developer.User.Email;
        if (previousEmail != email)
        {
            _notifications.EmailChanged(developer, previousEmail, email);
        }

        if (wasActive != request.IsActive)
        {
            _notifications.AccountStatusChanged(developer.User, developer);
        }

        if (!request.IsActive)
        {
            return;
        }

        if (!string.IsNullOrEmpty(request.NewPassword))
        {
            _notifications.PasswordReset(developer.User, developer);
        }

        if (developer.ManagerEmail != previousManager)
        {
            _notifications.ManagerAssigned(developer, email);
        }
    }

    /// <summary>Revokes the developer's devices and closes their open tasks.</summary>
    private async Task CloseAccessAsync(int developerId)
    {
        var devices = await _devices.Query().Where(device => device.DeveloperId == developerId && device.RevokedAt == null).ToListAsync();
        devices.ForEach(device => device.RevokedAt = DateTime.UtcNow);
        var openTasks = await _tasks.Query()
            .Where(task => task.Plan.DeveloperId == developerId && TaskStates.Open.Contains(task.Status))
            .ToListAsync();
        openTasks.ForEach(task => task.Skip("The developer account was deactivated."));
    }

    /// <summary>Removes the account, or deactivates it when audit history must be kept.</summary>
    public async Task<string> DeleteAsync(int developerId)
    {
        var developer = await FindAsync(developerId);
        var hasHistory = await _developers.Query()
            .AnyAsync(item => item.DeveloperId == developerId && (item.SetupPlans.Any() || item.Devices.Any()));

        if (hasHistory)
        {
            await DeactivateAsync(developer);
            return "Developer has onboarding history, so the account was deactivated and its devices were revoked.";
        }

        await _developers.Query()
            .Include(item => item.DeveloperProjects)
            .Include(item => item.Devices)
            .FirstAsync(item => item.DeveloperId == developerId);
        _users.Remove(developer.User);
        await _users.SaveAsync();
        _logger.LogInformation("Developer {DeveloperId} deleted", developerId);
        return "Developer deleted.";
    }

    private async Task DeactivateAsync(Developer developer)
    {
        var wasActive = developer.User.IsActive;
        developer.User.IsActive = false;
        if (wasActive)
        {
            _notifications.AccountStatusChanged(developer.User, developer);
            await _offboarding.StartAsync(developer);
        }

        developer.User.SessionVersion++;
        developer.Revision++;
        await CloseAccessAsync(developer.DeveloperId);
        await _developers.SaveAsync();
        _logger.LogInformation("Developer {DeveloperId} deactivated and devices revoked", developer.DeveloperId);
    }

    private async Task<Developer> FindAsync(int developerId) =>
        await _developers.Query().Include(developer => developer.User).FirstOrDefaultAsync(developer => developer.DeveloperId == developerId)
        ?? throw AppException.NotFound("Developer was not found.");

    private async Task<List<DeveloperDto>> ProjectToDtoAsync(IQueryable<Developer> query)
    {
        var cutoff = DateTime.UtcNow - AgentConnection.HeartbeatTimeout;
        var rows = await query
            .OrderBy(developer => developer.EmployeeCode)
            .Select(developer => new DeveloperDto(
                developer.DeveloperId,
                developer.User.Email,
                developer.FullName,
                developer.EmployeeCode,
                developer.OnboardingStatus,
                developer.User.IsActive,
                developer.Devices.Count(device => device.RevokedAt == null && device.Connection != null && device.Connection.LastHeartbeat >= cutoff),
                developer.Devices.Count(device => device.RevokedAt == null),
                0,
                0,
                developer.DeveloperProjects
                    .Where(link => !link.Project.IsArchived)
                    .Select(link => new ProjectRef(link.ProjectId, link.Project.Name))
                    .ToList(),
                developer.Revision,
                null,
                new DeveloperProfileDto(developer.PhoneNumber, developer.JobTitle, developer.Department, developer.Team,
                    developer.Location, developer.EmploymentType, developer.StartDate, developer.ManagerName, developer.ManagerEmail),
                developer.User.InvitationPending ? AccountStates.Invited
                    : !developer.User.EmailVerified ? AccountStates.Unverified
                    : developer.User.MustChangePassword ? AccountStates.TemporaryPassword
                    : AccountStates.Ready))
            .ToListAsync();

        var ids = rows.Select(row => row.DeveloperId).ToList();
        var counts = await _tasks.Query()
            .Where(task => ids.Contains(task.Plan.DeveloperId) && task.Plan.Status == SetupPlan.Active)
            .GroupBy(task => task.Plan.DeveloperId)
            .Select(group => new
            {
                DeveloperId = group.Key,
                Total = group.Count(),
                Completed = group.Count(task => task.Status == TaskStates.Completed)
            })
            .ToDictionaryAsync(count => count.DeveloperId);

        return rows
            .Select(row => counts.TryGetValue(row.DeveloperId, out var count)
                ? row with { CompletedTasks = count.Completed, TotalTasks = count.Total }
                : row)
            .ToList();
    }
}
