using System.Globalization;
using System.Text.Json;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services.Notifications;

/// <summary>
/// Queues notification emails. Each email is saved together with the caller's change, so a failed change
/// never sends one. Emails never contain passwords or keys. One-time account links are stored encrypted.
/// </summary>
public class NotificationService
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string NotYou = "If you did not expect this, contact your administrator right away.";

    private readonly IRepository<EmailNotification> _emails;
    private readonly IRepository<User> _users;
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<Project> _projects;
    private readonly EmailOptions _options;
    private readonly SecretLinks _links;

    public NotificationService(IRepository<EmailNotification> emails, IRepository<User> users, IRepository<Developer> developers,
        IRepository<Project> projects, IOptions<EmailOptions> options, SecretLinks links)
    {
        _emails = emails;
        _users = users;
        _developers = developers;
        _projects = projects;
        _options = options.Value;
        _links = links;
    }

    public bool CanSendLinks => _options.CanSendLinks;

    public async Task AccountLinkAsync(User user, string purpose, string token)
    {
        var name = user.Developer?.FullName;
        List<EmailDetail> details = [new("Account", user.Email)];
        switch (purpose)
        {
            case AccountToken.PasswordReset:
                QueueSecret(EmailKinds.PasswordResetLink, user.Email, name, "Reset your password",
                    [$"We received a request to reset your Developer Onboarding password. The link works once and expires in {AccountLinkLifetimes.Describe(AccountLinkLifetimes.PasswordReset)}.",
                        "If you did not ask for this, ignore this email. Your password stays the same."],
                    details, ("Choose a new password", $"/reset-password#token={token}"));
                break;
            case AccountToken.EmailVerification:
                QueueSecret(EmailKinds.EmailVerification, user.Email, name, "Verify your email address",
                    ["Confirm that this email address belongs to you to finish creating your Developer Onboarding account.",
                        $"The link expires in {AccountLinkLifetimes.Describe(AccountLinkLifetimes.EmailVerification)}. If you did not create this account, ignore this email."],
                    details, ("Verify email", $"/verify-email#token={token}"));
                break;
            case AccountToken.Invitation:
                var invitationDetails = user.Developer is { } developer ? ProfileDetails(developer, user.Email) : details;
                var projects = await AssignedProjectNamesAsync(user);
                if (projects.Count > 0)
                {
                    invitationDetails.Add(new("Projects", string.Join(", ", projects)));
                }

                QueueSecret(EmailKinds.Invitation, user.Email, name, "You are invited to Developer Onboarding",
                    ["An administrator created a Developer Onboarding account for you. Choose your password to get started.",
                        $"This invitation works once and expires in {AccountLinkLifetimes.Describe(AccountLinkLifetimes.Invitation)}."],
                    invitationDetails,
                    ("Accept invitation", $"/accept-invitation#token={token}"));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown account link.");
        }
    }

    public async Task DeveloperRegisteredAsync(User user)
    {
        var developer = user.Developer!;
        var details = ProfileDetails(developer, user.Email);
        if (user.EmailVerified)
        {
            RegistrationCompleted(user);
        }

        await AdminsAsync(EmailKinds.NewDeveloper, $"New developer registered: {NameOf(developer, user.Email)}",
            ["A developer registered an account. Review the profile and assign projects."], details, ("View developers", "/admin/developers"));
    }

    public void RegistrationCompleted(User user)
    {
        var developer = user.Developer!;
        Queue(EmailKinds.Registration, user.Email, developer.FullName, "Welcome to Developer Onboarding",
            ["Your developer account is ready.", "Connect your computer from the dashboard to begin. An administrator will assign your projects."],
            ProfileDetails(developer, user.Email), ("Open dashboard", "/developer"));
    }

    public async Task DeveloperCreatedAsync(User user, IReadOnlyCollection<int> projectIds)
    {
        var developer = user.Developer!;
        if (user.InvitationPending)
        {
            ManagerAssigned(developer, user.Email);
            return;
        }

        var projects = await ProjectNamesAsync(projectIds);
        var details = ProfileDetails(developer, user.Email);
        details.Add(new("Projects", string.Join(", ", projects)));

        Queue(EmailKinds.Welcome, user.Email, developer.FullName, "Your developer onboarding account is ready",
            [
                "An administrator created a Developer Onboarding account for you.",
                "Sign in with this email address and the temporary password your administrator shared with you, then change it from your account page.",
                "After signing in, connect your computer to start setting up your development environment."
            ],
            details, ("Sign in", "/"));
        ManagerAssigned(developer, user.Email);
    }

    public void ManagerAssigned(Developer developer, string email)
    {
        if (string.IsNullOrEmpty(developer.ManagerEmail) || developer.ManagerEmail == email)
        {
            return;
        }

        Queue(EmailKinds.ManagerNotice, developer.ManagerEmail, developer.ManagerName, $"{NameOf(developer, email)} has started onboarding",
            ["You are listed as this developer's manager. We will let you know when their development environment is ready."],
            ProfileDetails(developer, email));
    }

    public void PasswordChanged(User user) =>
        Queue(EmailKinds.PasswordChanged, user.Email, user.Developer?.FullName, "Your password was changed",
            ["The password for your Developer Onboarding account was changed and your other sessions were signed out.", NotYou],
            [new("Account", user.Email), When()]);

    public void PasswordReset(User user, Developer developer) =>
        Queue(EmailKinds.PasswordReset, user.Email, developer.FullName, "Your password was reset",
            ["An administrator reset your password. Ask them for the new temporary password, then change it after signing in.", NotYou],
            [new("Account", user.Email), When()], ("Sign in", "/"));

    public void EmailChanged(Developer developer, string previous, string current)
    {
        List<EmailDetail> details = [new("Previous email", previous), new("New email", current), When()];
        Queue(EmailKinds.EmailChanged, previous, developer.FullName, "Your sign-in email was changed",
            ["An administrator changed the email address used to sign in to your account. This address can no longer be used.", NotYou], details);
        Queue(EmailKinds.EmailChanged, current, developer.FullName, "This is now your sign-in email",
            ["Use this email address to sign in to Developer Onboarding from now on."], details, ("Sign in", "/"));
    }

    public void AccountStatusChanged(User user, Developer developer)
    {
        if (user.IsActive)
        {
            Queue(EmailKinds.AccountReactivated, user.Email, developer.FullName, "Your account is active again",
                ["An administrator reactivated your Developer Onboarding account. Pair your computer again to continue."],
                [new("Account", user.Email), When()], ("Sign in", "/"));
        }
        else
        {
            Queue(EmailKinds.AccountDeactivated, user.Email, developer.FullName, "Your account was deactivated",
                ["Your Developer Onboarding account was deactivated and your paired computers were disconnected.",
                    "Contact your administrator if you still need access."],
                [new("Account", user.Email), When()]);
        }
    }

    public async Task AccountLockedAsync(User user, TimeSpan duration)
    {
        Queue(EmailKinds.AccountLocked, user.Email, user.Developer?.FullName, "Your account was temporarily locked",
            [$"Too many incorrect passwords were entered for your account, so sign-in is blocked for {Math.Max(1, (int)Math.Round(duration.TotalMinutes))} minutes.",
                "If this was not you, change your password once you can sign in and tell your administrator."],
            [new("Account", user.Email), When()]);
        await _emails.SaveAsync();
    }

    public async Task ProjectAssignedAsync(int developerId, Project project)
    {
        if (await ActiveDeveloperAsync(developerId) is not { } developer)
        {
            return;
        }

        Queue(EmailKinds.ProjectAssigned, developer.User.Email, developer.FullName, $"You were added to {project.Name}",
            ["You have been assigned a new project. Open your dashboard to set up its development environment."],
            [new("Project", project.Name), new("Description", Shorten(project.Description, 300))], ("View my projects", "/developer/projects"));
    }

    public Task ProjectRemovedAsync(int developerId, string projectName) =>
        QueueProjectRemovalAsync(developerId, projectName, $"{projectName} was removed",
            "An administrator removed this project. Its open setup tasks were cancelled.");

    public Task ProjectUnassignedAsync(int developerId, string projectName) =>
        QueueProjectRemovalAsync(developerId, projectName, $"You were removed from {projectName}",
            "An administrator removed you from this project. Its pending setup tasks were cancelled.");

    private async Task QueueProjectRemovalAsync(int developerId, string projectName, string subject, string message)
    {
        if (await ActiveDeveloperAsync(developerId) is not { } developer)
        {
            return;
        }

        Queue(EmailKinds.ProjectRemoved, developer.User.Email, developer.FullName, subject,
            [message, "Files already on your computer were left in place."],
            [new("Project", projectName), When()]);
    }

    public void DevicePaired(Developer developer, Device device) =>
        QueueDevicePaired(developer, device, "A new computer was paired with your account.");

    public void DevicePairedAgain(Developer developer, Device device) =>
        QueueDevicePaired(developer, device, "This computer was paired again with your account.");

    private void QueueDevicePaired(Developer developer, Device device, string message) =>
        Queue(EmailKinds.DevicePaired, developer.User.Email, developer.FullName, $"{device.MachineName} was connected to your account",
            [message, "If you do not recognise this computer, disconnect it from the Computer page."],
            [new("Computer", device.MachineName), new("Operating system", device.OperatingSystem), When()], ("Manage computers", "/developer/agent"));

    public Task DeviceDisconnectedAsync(Device device) =>
        QueueDeviceDisconnectedAsync(device, "This computer was disconnected from your account.");

    public Task DeviceDisconnectedByAdminAsync(Device device) =>
        QueueDeviceDisconnectedAsync(device, "An administrator disconnected this computer from your account.");

    private async Task QueueDeviceDisconnectedAsync(Device device, string message)
    {
        if (await ActiveDeveloperAsync(device.DeveloperId) is not { } developer)
        {
            return;
        }

        Queue(EmailKinds.DeviceDisconnected, developer.User.Email, developer.FullName, $"{device.MachineName} was disconnected",
            [message,
                "Pair it again to continue setup on it."],
            [new("Computer", device.MachineName), When()], ("Manage computers", "/developer/agent"));
    }

    public async Task PlanOutdatedAsync(SetupPlan plan, string reason)
    {
        var assigned = await _developers.Query().AnyAsync(item => item.DeveloperId == plan.DeveloperId
            && item.DeveloperProjects.Any(link => link.ProjectId == plan.ProjectId));
        if (!assigned || await ActiveDeveloperAsync(plan.DeveloperId) is not { } developer)
        {
            return;
        }

        var project = await ProjectNameAsync(plan.ProjectId);
        Queue(EmailKinds.PlanOutdated, developer.User.Email, developer.FullName, $"Your setup plan for {project} needs updating",
            ["An administrator changed this project's setup. Generate a new setup plan to stay up to date."],
            [new("Project", project), new("Change", reason)], ("Open setup plan", "/developer/plan"));
    }

    public async Task TaskFailedAsync(OnboardingTask task)
    {
        if (await ActiveDeveloperAsync(task.Plan.DeveloperId) is not { } developer)
        {
            return;
        }

        // Execution output stays in the dashboard, where it is redacted and access-controlled.
        Queue(EmailKinds.TaskFailed, developer.User.Email, developer.FullName, $"Setup task failed: {task.Title}",
            ["A setup task on your computer did not finish. Open the task to see what happened and retry it."],
            [new("Task", task.Title), new("Project", await ProjectNameAsync(task.Plan.ProjectId)), When()],
            ("View task", $"/developer/tasks/{task.TaskId}"));
    }

    public async Task OnboardingCompletedAsync(Developer developer, IEnumerable<string> projects)
    {
        var user = developer.User ?? await _users.Query().FirstAsync(item => item.UserId == developer.UserId);
        if (!user.IsActive)
        {
            return;
        }

        var name = NameOf(developer, user.Email);
        List<EmailDetail> details = [new("Developer", name), new("Email", user.Email), new("Employee code", developer.EmployeeCode),
            new("Projects", string.Join(", ", projects)), When()];
        Queue(EmailKinds.OnboardingCompleted, user.Email, developer.FullName, "Your development environment is ready",
            ["Every setup task for your projects is complete. You are ready to start working."], details, ("Open dashboard", "/developer"));

        var subject = $"{name} completed onboarding";
        var admins = await AdminsAsync(EmailKinds.OnboardingCompleted, subject,
            ["This developer finished every setup task for their assigned projects."], details, ("View developers", "/admin/developers"));
        if (!string.IsNullOrEmpty(developer.ManagerEmail) && developer.ManagerEmail != user.Email && !admins.Contains(developer.ManagerEmail))
        {
            Queue(EmailKinds.OnboardingCompleted, developer.ManagerEmail, developer.ManagerName, subject,
                ["Your team member finished setting up their development environment."], details);
        }
    }

    public async Task OffboardingStartedAsync(Developer developer, IReadOnlyList<string> secrets)
    {
        var name = NameOf(developer, developer.User.Email);
        List<EmailDetail> details = [new("Developer", name), new("Email", developer.User.Email),
            new("Secrets", Shorten(string.Join("; ", secrets), 1000)), When()];
        await AdminsAsync(EmailKinds.RotateSecrets, $"Rotate shared secrets after {name} left",
            ["This developer received project environment variables. The Local Agent removes them from their computers when those computers next connect.",
                "Rotate the shared secrets listed here, because they may have been copied, and then mark them as rotated."],
            details, ("Open monitoring", "/admin/monitoring"));
    }

    public async Task ComplianceIssueAsync(Developer developer, string machineName, IReadOnlyList<string> issues)
    {
        var name = NameOf(developer, developer.User.Email);
        List<EmailDetail> details = [new("Developer", name), new("Computer", machineName),
            new("Issues", Shorten(string.Join("; ", issues), 1000)), When()];
        Queue(EmailKinds.ComplianceIssue, developer.User.Email, developer.FullName, $"{machineName} no longer meets your project requirements",
            ["A scheduled check found software that is missing or out of date. Generate a new setup plan to fix it."],
            details, ("Open setup plan", "/developer/plan"));
        await AdminsAsync(EmailKinds.ComplianceIssue, $"{machineName} is out of compliance",
            ["A scheduled check found that this computer no longer meets its project requirements."],
            details, ("Open monitoring", "/admin/monitoring"));
    }

    public async Task OnboardingOverdueAsync(Developer developer, DateTime dueAt, bool first)
    {
        var name = NameOf(developer, developer.User.Email);
        List<EmailDetail> details = [new("Developer", name), new("Email", developer.User.Email),
            new("Due", dueAt.ToString("d MMMM yyyy", CultureInfo.InvariantCulture))];
        Queue(EmailKinds.OnboardingOverdue, developer.User.Email, developer.FullName, "Finish setting up your development environment",
            ["Your developer onboarding is overdue. Open your dashboard to continue where you left off."],
            details, ("Open dashboard", "/developer"));
        if (!first)
        {
            return;
        }

        var subject = $"{name}'s onboarding is overdue";
        var admins = await AdminsAsync(EmailKinds.OnboardingOverdue, subject,
            ["This developer has not finished onboarding by the due date."], details, ("Open monitoring", "/admin/monitoring"));
        if (!string.IsNullOrEmpty(developer.ManagerEmail) && developer.ManagerEmail != developer.User.Email
            && !admins.Contains(developer.ManagerEmail))
        {
            Queue(EmailKinds.OnboardingOverdue, developer.ManagerEmail, developer.ManagerName, subject,
                ["Your team member has not finished setting up their development environment."], details);
        }
    }

    private async Task<List<string>> AdminsAsync(string kind, string subject, string[] paragraphs, List<EmailDetail> details, (string, string) action)
    {
        var admins = await _users.Query().Where(item => item.IsActive && item.Role.RoleName == RoleNames.Admin).Select(item => item.Email).ToListAsync();
        admins.ForEach(admin => Queue(kind, admin, null, subject, paragraphs, details, action));
        return admins;
    }

    private async Task<List<string>> AssignedProjectNamesAsync(User user)
    {
        var projectIds = user.Developer?.DeveloperProjects.Select(link => link.ProjectId).ToList() ?? [];
        if (projectIds.Count == 0 && user.Developer is { DeveloperId: > 0 } developer)
        {
            projectIds = await _developers.Query()
                .Where(item => item.DeveloperId == developer.DeveloperId)
                .SelectMany(item => item.DeveloperProjects.Select(link => link.ProjectId))
                .ToListAsync();
        }

        return await ProjectNamesAsync(projectIds);
    }

    private async Task<List<string>> ProjectNamesAsync(IReadOnlyCollection<int> projectIds) =>
        projectIds.Count == 0 ? []
            : await _projects.Query().Where(project => projectIds.Contains(project.ProjectId))
                .OrderBy(project => project.Name).Select(project => project.Name).ToListAsync();

    private Task<Developer?> ActiveDeveloperAsync(int developerId) =>
        _developers.Query().Include(item => item.User).FirstOrDefaultAsync(item => item.DeveloperId == developerId && item.User.IsActive);

    private async Task<string> ProjectNameAsync(int projectId) =>
        await _projects.Query().Where(item => item.ProjectId == projectId).Select(item => item.Name).FirstOrDefaultAsync() ?? string.Empty;

    private void Queue(string kind, string recipient, string? name, string subject, string[] paragraphs, List<EmailDetail> details,
        (string Label, string Path)? action = null)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(recipient))
        {
            return;
        }

        var title = Shorten(new string(subject.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim(), 200);
        EmailAction? link = action is { } target && _options.AppUrl.Length > 0
            ? new EmailAction(target.Label, _options.AppUrl.TrimEnd('/') + target.Path)
            : null;
        var content = new EmailContent(string.IsNullOrWhiteSpace(name) ? null : name, title, paragraphs.ToList(),
            details.Where(item => !string.IsNullOrWhiteSpace(item.Value)).ToList(), link);
        _emails.Add(CreateEmail(kind, recipient, title, content));
    }

    private void QueueSecret(string kind, string recipient, string? name, string subject, string[] paragraphs, List<EmailDetail> details,
        (string Label, string Path) action)
    {
        var content = new EmailContent(string.IsNullOrWhiteSpace(name) ? null : name, subject, paragraphs.ToList(),
            details.Where(item => !string.IsNullOrWhiteSpace(item.Value)).ToList(), null);
        var email = CreateEmail(kind, recipient, subject, content);
        email.ProtectedLink = _links.Protect(new EmailAction(action.Label, _options.AppUrl.TrimEnd('/') + action.Path));
        _emails.Add(email);
    }

    private static EmailNotification CreateEmail(string kind, string recipient, string subject, EmailContent content) => new()
    {
        Kind = kind,
        Recipient = recipient.Trim().ToLowerInvariant(),
        Subject = subject,
        Content = JsonSerializer.Serialize(content, Json)
    };

    private static List<EmailDetail> ProfileDetails(Developer developer, string email) =>
    [
        new("Name", developer.FullName),
        new("Email", email),
        new("Employee code", developer.EmployeeCode),
        new("Job title", developer.JobTitle),
        new("Department", developer.Department),
        new("Team", developer.Team),
        new("Location", developer.Location),
        new("Employment type", developer.EmploymentType),
        new("Start date", developer.StartDate?.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) ?? string.Empty),
        new("Manager", string.IsNullOrEmpty(developer.ManagerName) ? developer.ManagerEmail : developer.ManagerName)
    ];

    private static string NameOf(Developer developer, string email) => string.IsNullOrWhiteSpace(developer.FullName) ? email : developer.FullName;

    private static EmailDetail When() => new("Time", DateTime.UtcNow.ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture));

    private static string Shorten(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
}
