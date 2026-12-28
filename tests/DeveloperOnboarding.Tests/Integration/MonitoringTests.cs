using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class MonitoringTests(ApiFactory factory) : IntegrationTest(factory)
{
    [Fact]
    public async Task Deactivating_a_developer_cleans_up_secrets_and_asks_for_rotation()
    {
        var (world, agent, _, plan) = await FinishSetupAsync(withSecret: true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/cleanup")).StatusCode);

        (await world.Admin.DeleteAsync($"/api/developers/{plan.Tasks[0].DeveloperId}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
        var cleanup = (await agent.GetFromJsonAsync<CleanupRequest>("/api/agent/cleanup"))!;
        Assert.Equal("web", Assert.Single(cleanup.Folders).RepositoryFolder);
        (await agent.PostAsJsonAsync("/api/agent/cleanup", new CleanupResult(false, 0, "The .env file is read-only."))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/agent/cleanup")).StatusCode);
        (await agent.PostAsJsonAsync("/api/agent/cleanup", new CleanupResult(true, 1, null))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/cleanup")).StatusCode);

        var offboarding = (await MonitoringAsync(world)).Offboardings.Single(item => item.DeveloperId == plan.Tasks[0].DeveloperId);
        Assert.Equal(DeviceCleanup.Completed, Assert.Single(offboarding.Cleanups).Status);
        Assert.EndsWith(": API_KEY", Assert.Single(offboarding.SecretsToRotate));
        Assert.True(await CountEmailsAsync(EmailKinds.RotateSecrets, ApiFactory.AdminEmail) > 0);

        var rotate = $"/api/monitoring/offboardings/{offboarding.OffboardingId}/rotated";
        (await world.Admin.PostAsync(rotate, null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await world.Admin.PostAsync(rotate, null)).StatusCode);
    }

    [Fact]
    public async Task A_finished_computer_that_drifts_is_flagged_once()
    {
        var (world, agent, deviceId, plan) = await FinishSetupAsync();
        var email = plan.Tasks[0].DeveloperEmail;

        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        Assert.Empty((await MonitoringAsync(world)).Compliance.Single(item => item.DeviceId == deviceId).Issues);

        await UploadScanAsync(agent, ("nodejs", null), ("git", "2.45.1"));
        await UploadScanAsync(agent, ("nodejs", null), ("git", "2.45.1"));

        var issue = Assert.Single((await MonitoringAsync(world)).Compliance.Single(item => item.DeviceId == deviceId).Issues);
        Assert.Contains("Node.js", issue);
        Assert.Equal(1, await CountEmailsAsync(EmailKinds.ComplianceIssue, email));
    }

    [Fact]
    public async Task Scheduled_checks_request_scans_and_remind_overdue_developers()
    {
        var (world, _, deviceId, plan) = await PlanAsync();
        var developer = plan.Tasks[0];
        var later = DateTime.UtcNow.AddDays(8);
        await DatabaseAsync(db => db.AgentConnections.Where(item => item.DeviceId == deviceId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.LastHeartbeat, later)));

        await RunMonitoringAsync(later);
        await RunMonitoringAsync(later.AddHours(1));

        Assert.Equal(1, await CountEmailsAsync(EmailKinds.OnboardingOverdue, developer.DeveloperEmail));
        await DatabaseAsync(async db =>
        {
            Assert.NotNull((await db.Devices.SingleAsync(item => item.DeviceId == deviceId)).ScanRequestedAt);
            Assert.Equal(1, (await db.Developers.SingleAsync(item => item.DeveloperId == developer.DeveloperId)).OverdueReminders);
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.GetAsync("/api/monitoring")).StatusCode);
    }

    private async Task<(World World, HttpClient Agent, int DeviceId, PlanDto Plan)> FinishSetupAsync(bool withSecret = false)
    {
        var world = await ArrangeAsync();
        if (withSecret)
        {
            (await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/environment-variables",
                new { name = "API_KEY", value = "secret" })).EnsureSuccessStatusCode();
        }

        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        await ApproveAllAsync(world, plan);
        while (await agent.GetAsync("/api/agent/tasks/next") is { StatusCode: HttpStatusCode.OK } response)
        {
            var task = (await response.Content.ReadFromJsonAsync<AgentTask>())!;
            var verified = new List<ScannedSoftware> { new("nodejs", "Node.js", "20.11.0"), new("git", "Git", "2.45.1") };
            (await agent.PostAsJsonAsync($"/api/agent/tasks/{task.TaskId}/result",
                new TaskResultRequest(TaskStates.Completed, "log", null, 0, null, verified, DateTime.UtcNow, DateTime.UtcNow)))
                .EnsureSuccessStatusCode();
        }

        return (world, agent, deviceId, plan);
    }

    private async Task RunMonitoringAsync(DateTime now)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MonitoringService>().RunAsync(now);
    }

    private static async Task<MonitoringDto> MonitoringAsync(World world) =>
        (await world.Admin.GetFromJsonAsync<MonitoringDto>("/api/monitoring"))!;

    private async Task<int> CountEmailsAsync(string kind, string recipient)
    {
        var count = 0;
        await DatabaseAsync(async db => count = await db.EmailNotifications.CountAsync(item => item.Kind == kind && item.Recipient == recipient));
        return count;
    }
}
