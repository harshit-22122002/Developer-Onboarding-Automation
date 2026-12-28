using System.Globalization;
using System.Text.RegularExpressions;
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
    private static readonly Regex PhonePattern = new(@"^\+?(\([0-9]+\)|[0-9])([ -]?(\([0-9]+\)|[0-9]))*\z", RegexOptions.Compiled);
    private readonly NotificationService _notifications;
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
        NotificationService notifications,
        ILogger<DeveloperService> logger)
    {
        _changes = changes;
        _notifications = notifications;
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
        string email, string password, string? fullName, string? employeeCode, IReadOnlyCollection<int>? projectIds = null,
        DeveloperProfileRequest? profile = null)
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

        if (profile is not null)
        {
            ApplyProfile(user.Developer, profile, normalized, creating: true);
        }

        // One save keeps the login, the developer profile, the project assignments and the welcome email together.
        _users.Add(user);
        await _notifications.DeveloperCreatedAsync(user, projectIds ?? Array.Empty<int>(), selfRegistered: profile is null);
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
        Require(request.JobTitle, "jobTitle", "Enter a job title.");
        Require(request.Department, "department", "Enter a department.");
        Require(request.EmploymentType, "employmentType", "Choose an employment type.");
        Require(request.StartDate, "startDate", "Choose a start date.");

        var projectIds = (request.ProjectIds ?? new List<int>()).Distinct().ToList();
        if (await _projects.Query().CountAsync(item => projectIds.Contains(item.ProjectId) && !item.IsArchived) != projectIds.Count)
        {
            throw AppException.Invalid("projectIds", "One or more projects do not exist.");
        }

        var user = await CreateAccountAsync(request.Email, request.Password, request.FullName, request.EmployeeCode, projectIds, request);
        return await GetAsync(user.Developer!.DeveloperId) with { Warnings = await _changes.ConflictsAsync(projectIds) };
    }

    public async Task<DeveloperDto> UpdateAsync(int developerId, UpdateDeveloperRequest request)
    {
        var developer = await FindAsync(developerId);
        var email = request.Email.Trim().ToLowerInvariant();
        var code = request.EmployeeCode.Trim();

        var revision = Revisions.Next(developer.Revision, request.Revision, "developer");
        if (email != developer.User.Email && !ValidEmailAttribute.IsValidAddress(email))
        {
            throw AppException.Invalid("email", "Enter a valid email address, such as name@company.com.");
        }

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
        var reactivating = !developer.User.IsActive && request.IsActive;
        var previousEmail = developer.User.Email;
        var previousManager = developer.ManagerEmail;
        if (developer.User.Email != email || deactivating || !string.IsNullOrEmpty(request.NewPassword))
        {
            developer.User.SessionVersion++;
        }

        // Older accounts may lack these details, but details that were filled in cannot be cleared.
        KeepFilled(developer.FullName, request.FullName, "fullName", "Enter the developer's full name.");
        KeepFilled(developer.JobTitle, request.JobTitle, "jobTitle", "Enter a job title.");
        KeepFilled(developer.Department, request.Department, "department", "Enter a department.");
        KeepFilled(developer.EmploymentType, request.EmploymentType, "employmentType", "Choose an employment type.");
        if (developer.StartDate is not null && request.StartDate is not null)
        {
            Require(request.StartDate, "startDate", "Choose a start date.");
        }

        ApplyProfile(developer, request, email, creating: false);
        developer.User.Email = email;
        if (request.FullName is not null)
        {
            var fullName = request.FullName.Trim();
            if (fullName != developer.FullName)
            {
                EnsurePersonName(fullName, "fullName", "Full name");
            }

            developer.FullName = fullName;
        }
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

        if (previousEmail != email)
        {
            _notifications.EmailChanged(developer, previousEmail, email);
        }

        if (deactivating || reactivating)
        {
            _notifications.AccountStatusChanged(developer.User, developer);
        }

        if (request.IsActive)
        {
            if (!string.IsNullOrEmpty(request.NewPassword))
            {
                _notifications.PasswordReset(developer.User, developer);
            }

            if (developer.ManagerEmail != previousManager)
            {
                _notifications.ManagerAssigned(developer, email);
            }
        }

        await _developers.SaveAsync();
        return await GetAsync(developerId);
    }

    private static void Require(string? value, string field, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw AppException.Invalid(field, message);
        }
    }

    private static string AssignText(string current, string? requested, string field, string label, bool creating, bool meaningful)
    {
        if (requested is null)
        {
            return current;
        }

        var value = requested.Trim();
        if (value.Length > 0 && (creating || value != current))
        {
            if (meaningful)
            {
                EnsureMeaningful(value, field, label);
            }
            else
            {
                EnsurePersonName(value, field, label);
            }
        }

        return value;
    }

    private static void EnsureMeaningful(string value, string field, string label)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"[\p{L}\p{Nd}]"))
        {
            throw AppException.Invalid(field, $"{label} must include at least one letter or number.");
        }
    }

    private static void EnsurePersonName(string value, string field, string label)
    {
        if (!new PersonNameAttribute().IsValid(value))
        {
            throw AppException.Invalid(field, $"{label} can contain only letters, spaces, apostrophes, hyphens and full stops.");
        }
    }

    private static void KeepFilled(string current, string? requested, string field, string message)
    {
        if (current.Length > 0 && requested is not null)
        {
            Require(requested, field, message);
        }
    }

    private static void ApplyProfile(Developer developer, DeveloperProfileRequest request, string email, bool creating)
    {
        if (request.PhoneNumber?.Trim() is { } phone)
        {
            var digits = phone.Count(char.IsAsciiDigit);
            if (phone.Length > 0 && (creating || phone != developer.PhoneNumber)
                && (!PhonePattern.IsMatch(phone) || digits is < 7 or > 15))
            {
                throw AppException.Invalid("phoneNumber", "Enter a valid phone number with 7 to 15 digits, such as +91 98765 43210.");
            }

            developer.PhoneNumber = phone;
        }

        if (request.EmploymentType?.Trim() is { } type)
        {
            if (type.Length > 0 && (creating || type != developer.EmploymentType)
                && !DeveloperProfileRequest.EmploymentTypes.Contains(type))
            {
                throw AppException.Invalid("employmentType", "Choose Full-time, Part-time, Contract or Intern.");
            }

            developer.EmploymentType = type;
        }

        if (request.StartDate?.Trim() is { } start)
        {
            if (start.Length == 0)
            {
                developer.StartDate = null;
            }
            else if (!DateOnly.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw AppException.Invalid("startDate", "Enter a valid start date.");
            }
            else
            {
                var today = DateOnly.FromDateTime(DateTime.UtcNow);
                if (date != developer.StartDate && (date.Year < 1970 || date > today.AddYears(1)))
                {
                    throw AppException.Invalid("startDate", "Start date must be from 1 January 1970 up to one year from today.");
                }

                developer.StartDate = date;
            }
        }

        developer.JobTitle = AssignText(developer.JobTitle, request.JobTitle, "jobTitle", "Job title", creating, meaningful: true);
        developer.Department = AssignText(developer.Department, request.Department, "department", "Department", creating, meaningful: true);
        developer.Team = AssignText(developer.Team, request.Team, "team", "Team", creating, meaningful: true);
        developer.Location = AssignText(developer.Location, request.Location, "location", "Location", creating, meaningful: true);
        developer.ManagerName = AssignText(developer.ManagerName, request.ManagerName, "managerName", "Manager name", creating, meaningful: false);
        if (request.ManagerEmail?.Trim() is { } managerEmail)
        {
            managerEmail = managerEmail.ToLowerInvariant();
            if (managerEmail.Length > 0 && (creating || managerEmail != developer.ManagerEmail)
                && !ValidEmailAttribute.IsValidAddress(managerEmail))
            {
                throw AppException.Invalid("managerEmail", "Enter a valid email address, such as name@company.com.");
            }

            developer.ManagerEmail = managerEmail;
        }

        if (developer.ManagerEmail == email)
        {
            throw AppException.Invalid("managerEmail", "The manager's email must be different from the developer's email.");
        }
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
            var wasActive = developer.User.IsActive;
            developer.User.IsActive = false;
            if (wasActive)
            {
                _notifications.AccountStatusChanged(developer.User, developer);
            }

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
                Profile = new DeveloperProfileDto(item.PhoneNumber, item.JobTitle, item.Department, item.Team, item.Location,
                    item.EmploymentType, item.StartDate, item.ManagerName, item.ManagerEmail),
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
            item.Revision,
            Profile: item.Profile)).ToList();
    }
}
