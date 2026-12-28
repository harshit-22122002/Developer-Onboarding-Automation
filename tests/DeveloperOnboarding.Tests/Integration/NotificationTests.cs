using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.Controllers;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

public partial class OnboardingWorkflowTests
{
    [Fact]
    public async Task Developer_profiles_are_saved_validated_and_kept_by_partial_updates()
    {
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"profile-{suffix}@test.local";
        var manager = $"manager-{suffix}@test.local";

        var response = await admin.PostAsJsonAsync("/api/developers", new
        {
            email, password = ApiFactory.Password, fullName = "Asha Rao", phoneNumber = "+91 98765 43210", jobTitle = "Engineer",
            department = "Engineering", team = "Core", location = "Pune", employmentType = "Full-time", startDate = "2026-01-05",
            managerName = "Ravi", managerEmail = manager.ToUpperInvariant()
        });
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<DeveloperDto>())!;
        Assert.Equal(new DeveloperProfileDto("+91 98765 43210", "Engineer", "Engineering", "Core", "Pune", "Full-time",
            new DateOnly(2026, 1, 5), "Ravi", manager), created.Profile);

        var welcome = Assert.Single(await EmailsAsync(email));
        Assert.Equal(EmailKinds.Welcome, welcome.Kind);
        Assert.DoesNotContain(ApiFactory.Password, welcome.Content);
        Assert.Contains("Engineer", welcome.Content);
        Assert.Equal(EmailKinds.ManagerNotice, Assert.Single(await EmailsAsync(manager)).Kind);

        var update = await admin.PutAsJsonAsync($"/api/developers/{created.DeveloperId}",
            new { email, created.EmployeeCode, fullName = "Asha Rao", team = "", isActive = true });
        update.EnsureSuccessStatusCode();
        var updated = (await update.Content.ReadFromJsonAsync<DeveloperDto>())!;
        Assert.Equal(created.Profile! with { Team = "" }, updated.Profile);

        foreach (var (field, value) in new[]
        {
            ("phoneNumber", "12ab"), ("employmentType", "Forever"), ("startDate", "05/01/2026"), ("startDate", "2999-01-01"),
            ("managerEmail", "nope"), ("managerEmail", $"bad-{suffix}@test.local"), ("jobTitle", new string('x', 101))
        })
        {
            var body = new Dictionary<string, string> { ["email"] = $"bad-{suffix}@test.local", ["password"] = ApiFactory.Password, [field] = value };
            await AssertFieldError(await admin.PostAsJsonAsync("/api/developers", body), HttpStatusCode.BadRequest, field);
        }

        Assert.Empty(await EmailsAsync($"bad-{suffix}@test.local"));
    }

    [Fact]
    public async Task Account_security_events_send_emails()
    {
        var world = await ArrangeAsync();
        var me = (await world.Developer.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me"))!;
        var client = _factory.CreateClient();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await client.PostAsJsonAsync("/api/auth/login", new { me.Email, password = "Wrong#Pass1" });
        }

        var developer = (await world.Admin.GetFromJsonAsync<DeveloperDto>($"/api/developers/{me.DeveloperId}"))!;
        var moved = $"moved-{me.Email}";
        (await world.Admin.PutAsJsonAsync($"/api/developers/{me.DeveloperId}",
            new { email = moved, developer.EmployeeCode, isActive = true, newPassword = "Reset#Pass2026" })).EnsureSuccessStatusCode();
        var fresh = await _factory.SignInAsync(moved, "Reset#Pass2026");
        (await fresh.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "Reset#Pass2026", newPassword = "Changed#Pass2026" }))
            .EnsureSuccessStatusCode();
        foreach (var isActive in new[] { false, true })
        {
            (await world.Admin.PutAsJsonAsync($"/api/developers/{me.DeveloperId}", new { email = moved, developer.EmployeeCode, isActive }))
                .EnsureSuccessStatusCode();
        }

        Assert.Equal(new[] { EmailKinds.Welcome, EmailKinds.AccountLocked, EmailKinds.EmailChanged }, (await EmailsAsync(me.Email)).Select(item => item.Kind));
        var after = await EmailsAsync(moved);
        Assert.Equal(new[] { EmailKinds.EmailChanged, EmailKinds.PasswordReset, EmailKinds.PasswordChanged, EmailKinds.AccountDeactivated, EmailKinds.AccountReactivated },
            after.Select(item => item.Kind));
        Assert.DoesNotContain(after, item => item.Content.Contains("Pass2026"));
    }

    [Fact]
    public async Task Onboarding_events_send_emails()
    {
        var (world, agent, deviceId, plan) = await PlanAsync();
        var developer = (await world.Admin.GetFromJsonAsync<DeveloperDto>($"/api/developers/{plan.DeveloperId}"))!;
        var manager = $"boss-{developer.Email}";
        (await world.Admin.PutAsJsonAsync($"/api/developers/{plan.DeveloperId}",
            new { developer.Email, developer.EmployeeCode, isActive = true, managerEmail = manager })).EnsureSuccessStatusCode();

        var taskId = plan.Tasks[0].TaskId;
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).EnsureSuccessStatusCode();
        Assert.Equal(taskId, (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!.TaskId);
        (await ReportAsync(agent, taskId, "Failed", "")).EnsureSuccessStatusCode();

        foreach (var key in new[] { SoftwareCatalog.VsCode, SoftwareCatalog.Docker })
        {
            (await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/requirements", new { softwareKey = key, versionRule = "Latest" }))
                .EnsureSuccessStatusCode();
        }

        var other = await CreateProjectAsync(world.Admin, $"Other {Guid.NewGuid():N}");
        (await world.Admin.PostAsync($"/api/projects/{other.ProjectId}/developers/{plan.DeveloperId}", null)).EnsureSuccessStatusCode();
        await DatabaseAsync(async db =>
        {
            await db.AIPlans.Where(item => item.PlanId == plan.PlanId).ExecuteUpdateAsync(update => update.SetProperty(item => item.OutdatedReason, (string?)null));
            await db.OnboardingTasks.Where(item => item.PlanId == plan.PlanId).ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, TaskStates.Completed));
        });
        (await world.Admin.DeleteAsync($"/api/projects/{other.ProjectId}/developers/{plan.DeveloperId}")).EnsureSuccessStatusCode();
        (await world.Developer.PostAsJsonAsync("/api/agent/disconnect", new { deviceId })).EnsureSuccessStatusCode();

        var kinds = (await EmailsAsync(developer.Email)).Select(item => item.Kind).ToList();
        Assert.Equal(new[]
        {
            EmailKinds.Welcome, EmailKinds.DevicePaired, EmailKinds.TaskFailed, EmailKinds.PlanOutdated, EmailKinds.ProjectAssigned,
            EmailKinds.ProjectRemoved, EmailKinds.OnboardingCompleted, EmailKinds.DeviceDisconnected
        }, kinds);
        Assert.Equal(new[] { EmailKinds.ManagerNotice, EmailKinds.OnboardingCompleted }, (await EmailsAsync(manager)).Select(item => item.Kind));
        Assert.Contains(await EmailsAsync(ApiFactory.AdminEmail), item => item.Kind == EmailKinds.OnboardingCompleted && item.Content.Contains(developer.Email));
    }

    [Fact]
    public async Task Self_registration_notifies_the_developer_and_admins()
    {
        var email = $"self-{Guid.NewGuid():N}@company.local";
        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new { email, password = ApiFactory.Password })).EnsureSuccessStatusCode();

        Assert.Equal(EmailKinds.Registration, Assert.Single(await EmailsAsync(email)).Kind);
        Assert.Contains(await EmailsAsync(ApiFactory.AdminEmail), item => item.Kind == EmailKinds.NewDeveloper && item.Subject.Contains(email));
    }

    [Fact]
    public async Task Queued_emails_are_delivered_and_failures_can_be_retried()
    {
        var world = await ArrangeAsync();
        var me = (await world.Developer.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me"))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.GetAsync("/api/emails")).StatusCode);
        var id = Assert.Single(await EmailsAsync(me.Email)).EmailNotificationId;
        await DatabaseAsync(db => db.EmailNotifications.Where(item => item.EmailNotificationId != id && item.Status == EmailNotification.Pending)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, EmailNotification.Sent)));

        try
        {
            _factory.Mail.Result = new DeliveryResult(false, Configuration: true, Error: "Unauthorized");
            await DispatchAsync();
            var blocked = Assert.Single(await EmailsAsync(me.Email));
            Assert.Equal(EmailNotification.Pending, blocked.Status);
            Assert.Equal(0, blocked.Attempts);

            await DatabaseAsync(db => db.EmailNotifications.Where(item => item.EmailNotificationId == id)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.NextAttemptAt, DateTime.UtcNow.AddSeconds(-1))));
            _factory.Mail.Result = new DeliveryResult(false, Error: "Temporary outage");
            await DispatchAsync();
            var waiting = Assert.Single(await EmailsAsync(me.Email));
            Assert.Equal(EmailNotification.Pending, waiting.Status);
            Assert.Equal(1, waiting.Attempts);
            Assert.True(waiting.NextAttemptAt > DateTime.UtcNow);

            await DatabaseAsync(db => db.EmailNotifications.Where(item => item.EmailNotificationId == id)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.NextAttemptAt, DateTime.UtcNow.AddSeconds(-1))));
            _factory.Mail.Result = new DeliveryResult(false, Retryable: false, Error: "Mailbox unavailable");
            await DispatchAsync();
            var failed = Assert.Single((await world.Admin.GetFromJsonAsync<List<EmailDto>>("/api/emails?status=Failed"))!, item => item.EmailId == id);
            Assert.Equal("Mailbox unavailable", failed.LastError);
            Assert.NotEmpty(failed.Content!.Paragraphs);

            _factory.Mail.Result = new DeliveryResult(true);
            (await world.Admin.PostAsync($"/api/emails/{id}/retry", null)).EnsureSuccessStatusCode();
            await DispatchAsync();
            await DispatchAsync();
            Assert.Equal(EmailNotification.Sent, Assert.Single(await EmailsAsync(me.Email)).Status);
            Assert.Single(_factory.Mail.Delivered, item => item.EmailNotificationId == id);
            Assert.Equal(HttpStatusCode.Conflict, (await world.Admin.PostAsync($"/api/emails/{id}/retry", null)).StatusCode);
        }
        finally
        {
            _factory.Mail.Result = new DeliveryResult(true);
        }
    }

    private async Task DispatchAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().DispatchAsync();
    }

    private async Task<List<EmailNotification>> EmailsAsync(string recipient)
    {
        var emails = new List<EmailNotification>();
        await DatabaseAsync(async db => emails = await db.EmailNotifications.AsNoTracking()
            .Where(item => item.Recipient == recipient).OrderBy(item => item.EmailNotificationId).ToListAsync());
        return emails;
    }
}
