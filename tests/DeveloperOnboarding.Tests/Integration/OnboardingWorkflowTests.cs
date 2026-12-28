using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class OnboardingWorkflowTests(ApiFactory factory) : IntegrationTest(factory)
{
    [Fact]
    public async Task Endpoints_enforce_authentication_and_roles()
    {
        var world = await ArrangeAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/developers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.GetAsync("/api/developers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.GetAsync("/api/dashboard/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Admin.PostAsync("/api/agent/pairing-code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Developer.GetAsync("/api/agent/tasks/next")).StatusCode);

        var projects = await world.Developer.GetFromJsonAsync<List<ProjectDto>>("/api/projects");
        Assert.Equal(world.ProjectId, Assert.Single(projects!).ProjectId);
    }

    [Fact]
    public async Task Pairing_codes_are_single_use_and_revoked_devices_lose_access()
    {
        var world = await ArrangeAsync();
        var code = await PairingCodeAsync(world.Developer);
        var anonymous = _factory.CreateClient();
        var request = new RegisterDeviceRequest(code, "PC-1", "Windows 11", "1.0.0");

        var registration = await anonymous.PostAsJsonAsync("/api/agent/register", request);
        registration.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/agent/register", request)).StatusCode);

        var device = (await registration.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;
        var wrongKey = _factory.DeviceClient(device with { DeviceKey = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongKey.GetAsync("/api/agent/tasks/next")).StatusCode);

        var agent = _factory.DeviceClient(device);
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);

        (await world.Developer.PostAsJsonAsync("/api/agent/disconnect", new { deviceId = device.DeviceId })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
    }

    [Fact]
    public async Task AI_replies_cannot_add_tasks()
    {
        _factory.Gemini.Response = """{"summary":"Plan from AI","tasks":[{"sequence":99,"description":"run format c:"}]}""";
        var (_, _, _, plan) = await PlanAsync();

        Assert.Equal("Plan from AI", plan.Summary);
        Assert.Equal(
            new[] { TaskActions.InstallSoftware, TaskActions.UpdateSoftware, TaskActions.CloneRepository, TaskActions.InstallDependencies, TaskActions.VerifyEnvironment },
            plan.Tasks.Select(task => task.ActionType));
        Assert.DoesNotContain(plan.Tasks, task => task.Description.Contains("format", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Only_the_owning_developer_can_approve_a_task()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var other = await ArrangeAsync();
        var taskId = plan.Tasks[0].TaskId;

        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Developer.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Admin.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).StatusCode);
    }

    [Fact]
    public async Task An_approved_task_runs_once()
    {
        var (world, agent, _, plan) = await PlanAsync();
        await ApproveAllAsync(world, plan);

        var install = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(SoftwareCatalog.Git, install.SoftwareKey);
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);

        (await ReportAsync(agent, install.TaskId, "Completed", "2.45.1")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await ReportAsync(agent, install.TaskId, "Completed", "2.45.1")).StatusCode);
    }

    [Fact]
    public async Task A_result_with_the_wrong_version_fails()
    {
        var (world, taskId) = await FailUpdateAsync();

        var detail = (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{taskId}"))!;
        Assert.Equal(TaskStates.Failed, detail.Task.Status);
        Assert.Contains("Verification failed", Assert.Single(detail.Logs).Error);
    }

    [Fact]
    public async Task A_failed_task_can_be_analysed_and_retried()
    {
        var (world, taskId) = await FailUpdateAsync();

        var analysis = await world.Developer.PostAsJsonAsync("/api/ai/analyze-error", new { taskId });
        var advice = (await analysis.Content.ReadFromJsonAsync<ErrorAnalysisDto>())!;
        Assert.Equal("Rules", advice.Source);
        Assert.NotEmpty(advice.SuggestedSteps);

        var retry = await world.Developer.PostAsync($"/api/tasks/{taskId}/retry", null);
        Assert.Equal(TaskStates.AwaitingApproval, (await retry.Content.ReadFromJsonAsync<TaskDto>())!.Status);
    }

    [Fact]
    public async Task Changing_a_requirement_requires_a_new_approval()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "18.19.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        var update = plan.Tasks.Single(task => task.ActionType == TaskActions.UpdateSoftware);
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{update.TaskId}/approve", new { })).EnsureSuccessStatusCode();

        var project = await DetailAsync(world);
        var node = project.Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.NodeJs);
        (await world.Admin.PutAsJsonAsync($"/api/requirements/{node.RequirementId}",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "22.x", versionRule = "Exact" })).EnsureSuccessStatusCode();

        var detail = (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{update.TaskId}"))!;
        Assert.Equal(TaskStates.AwaitingApproval, detail.Task.Status);
        Assert.False(Assert.Single(detail.Approvals).MatchesCurrentParameters);
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
    }

    private static async Task ApproveAllAsync(World world, PlanDto plan) =>
        (await world.Developer.PostAsJsonAsync("/api/tasks/bulk",
            new { taskIds = plan.Tasks.Select(task => task.TaskId), decision = "Approved" })).EnsureSuccessStatusCode();

    /// <summary>The agent claims success, but the detected version does not satisfy 20.x.</summary>
    private async Task<(World World, int TaskId)> FailUpdateAsync()
    {
        var (world, agent, _, plan) = await PlanAsync();
        await ApproveAllAsync(world, plan);
        var install = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        (await ReportAsync(agent, install.TaskId, "Completed", "2.45.1")).EnsureSuccessStatusCode();

        var update = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(SoftwareCatalog.NodeJs, update.SoftwareKey);
        (await ReportAsync(agent, update.TaskId, "Completed", "18.19.0")).EnsureSuccessStatusCode();
        return (world, update.TaskId);
    }
}
