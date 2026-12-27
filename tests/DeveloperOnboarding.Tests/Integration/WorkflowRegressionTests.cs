using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

public partial class OnboardingWorkflowTests
{
    [Fact]
    public async Task A_task_cannot_run_parameters_the_project_no_longer_has()
    {
        var (world, _, _, plan) = await PlanAsync();
        var clone = plan.Tasks.Single(task => task.ActionType == TaskActions.CloneRepository);
        var project = await DetailAsync(world);
        var repository = project.Repositories.Single();

        (await world.Admin.PutAsJsonAsync($"/api/repositories/{repository.RepositoryId}",
            new { name = "web", url = "https://github.com/octocat/Spoon-Knife.git", branch = "main", dependencyType = "Npm" })).EnsureSuccessStatusCode();

        var retry = await world.Developer.PostAsync($"/api/tasks/{clone.TaskId}/retry", null);
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Contains("new plan", await retry.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_rejected_task_cannot_be_approved_after_its_requirement_changes()
    {
        var (world, _, _, plan) = await PlanAsync();
        var update = plan.Tasks.Single(task => task.ActionType == TaskActions.UpdateSoftware);
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{update.TaskId}/reject", new { })).EnsureSuccessStatusCode();
        var node = (await DetailAsync(world)).Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.NodeJs);

        (await world.Admin.PutAsJsonAsync($"/api/requirements/{node.RequirementId}",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "22.x", versionRule = "Exact" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await world.Developer.PostAsJsonAsync($"/api/tasks/{update.TaskId}/approve", new { })).StatusCode);
    }

    [Fact]
    public async Task Unassigned_developers_cannot_approve_or_retry()
    {
        var (world, _, _, plan) = await PlanAsync();
        var developer = (await DetailAsync(world)).Developers.Single();

        (await world.Admin.DeleteAsync($"/api/projects/{world.ProjectId}/developers/{developer.DeveloperId}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await world.Developer.PostAsync($"/api/tasks/{plan.Tasks[0].TaskId}/retry", null)).StatusCode);
    }

    [Fact]
    public async Task Verification_waits_for_the_other_tasks_to_be_decided()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var verify = plan.Tasks.Single(task => task.ActionType == TaskActions.VerifyEnvironment);

        (await world.Developer.PostAsJsonAsync($"/api/tasks/{verify.TaskId}/approve", new { })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
    }

    [Fact]
    public async Task A_task_lost_by_the_agent_is_failed_so_it_can_be_retried()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var git = plan.Tasks[0];
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{git.TaskId}/approve", new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
        await DatabaseAsync(db => db.OnboardingTasks.Where(item => item.TaskId == git.TaskId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.StartedAt, DateTime.UtcNow.AddMinutes(-5))));

        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);

        var detail = (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{git.TaskId}"))!;
        Assert.Equal(TaskStates.Failed, detail.Task.Status);
        (await world.Developer.PostAsync($"/api/tasks/{git.TaskId}/retry", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_decision_cannot_overwrite_a_task_that_was_just_claimed()
    {
        var (_, _, _, plan) = await PlanAsync();
        var taskId = plan.Tasks[0].TaskId;

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await db.OnboardingTasks.SingleAsync(item => item.TaskId == taskId);
        await DatabaseAsync(other => other.OnboardingTasks.Where(item => item.TaskId == taskId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Status, TaskStates.Running)));
        stale.Status = TaskStates.Rejected;

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_new_plan_replaces_the_one_left_on_a_disconnected_computer()
    {
        var (world, _, deviceId, first) = await PlanAsync();
        (await world.Developer.PostAsJsonAsync("/api/agent/disconnect", new { deviceId })).EnsureSuccessStatusCode();
        var (agent, newDeviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.1"), ("git", "2.45.1"));

        await GeneratePlanAsync(world, newDeviceId);

        await DatabaseAsync(async db => Assert.Equal(AIPlan.Superseded, (await db.AIPlans.SingleAsync(item => item.PlanId == first.PlanId)).Status));
    }

    [Fact]
    public async Task Simultaneous_plan_requests_leave_one_active_plan()
    {
        var (world, _, deviceId, _) = await PlanAsync();

        for (var round = 0; round < 3; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => GeneratePlanAsync(world, deviceId)));

            await DatabaseAsync(async db => Assert.Single(await db.AIPlans
                .Where(item => item.ProjectId == world.ProjectId && item.Status == AIPlan.Active)
                .ToListAsync()));
        }
    }

    [Fact]
    public async Task Deactivating_a_developer_closes_open_tasks()
    {
        var (world, _, _, plan) = await PlanAsync();
        var developer = (await DetailAsync(world)).Developers.Single();

        (await world.Admin.DeleteAsync($"/api/developers/{developer.DeveloperId}")).EnsureSuccessStatusCode();

        await DatabaseAsync(async db => Assert.All(await db.OnboardingTasks.Where(item => item.PlanId == plan.PlanId).ToListAsync(),
            task => Assert.Equal(TaskStates.Skipped, task.Status)));
    }

    [Fact]
    public async Task Names_that_share_a_folder_are_refused()
    {
        var world = await ArrangeAsync();
        var repository = new { name = "WEB", url = "https://github.com/octocat/Spoon-Knife.git", branch = "main" };

        Assert.Equal(HttpStatusCode.Conflict,
            (await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/repositories", repository)).StatusCode);

        var name = (await DetailAsync(world)).Name;
        Assert.Equal(HttpStatusCode.Conflict,
            (await world.Admin.PostAsJsonAsync("/api/projects", new { name = name.Replace(' ', '-') })).StatusCode);
    }

    [Fact]
    public async Task Null_entries_in_a_scan_are_ignored()
    {
        var world = await ArrangeAsync();
        var (agent, _) = await ConnectAsync(world.Developer);

        var response = await agent.PostAsJsonAsync("/api/agent/environment/scan",
            new { machineName = "PC-1", osInfo = "Windows 11", software = new object?[] { null } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Node 18 and no Git, so the plan updates Node, installs Git, clones, installs dependencies and verifies.</summary>
    private async Task<(World World, HttpClient Agent, int DeviceId, PlanDto Plan)> PlanAsync()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "18.19.0"), ("git", null));
        return (world, agent, deviceId, await GeneratePlanAsync(world, deviceId));
    }

    private static async Task<ProjectDetailDto> DetailAsync(World world) =>
        (await world.Admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!;

    private async Task DatabaseAsync(Func<AppDbContext, Task> work)
    {
        using var scope = _factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
