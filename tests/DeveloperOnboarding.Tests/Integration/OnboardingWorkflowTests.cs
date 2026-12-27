using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Integration;

public partial class OnboardingWorkflowTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public OnboardingWorkflowTests(ApiFactory factory)
    {
        _factory = factory;
    }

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
    public async Task Only_approved_tasks_run_once_and_results_are_verified()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "18.19.0"), ("git", null));

        // An AI reply that tries to add work changes nothing but the wording.
        _factory.Gemini.Response = """{"summary":"Plan from AI","tasks":[{"sequence":99,"description":"run format c:"}]}""";
        var plan = await GeneratePlanAsync(world, deviceId);
        _factory.Gemini.Response = null;

        Assert.Equal("Plan from AI", plan.Summary);
        Assert.Equal(
            new[] { TaskActions.InstallSoftware, TaskActions.UpdateSoftware, TaskActions.CloneRepository, TaskActions.InstallDependencies, TaskActions.VerifyEnvironment },
            plan.Tasks.Select(task => task.ActionType));
        Assert.DoesNotContain(plan.Tasks, task => task.Description.Contains("format", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);

        var other = await ArrangeAsync();
        var taskId = plan.Tasks[0].TaskId;
        Assert.Equal(HttpStatusCode.NotFound, (await other.Developer.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Admin.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).StatusCode);

        var bulk = await world.Developer.PostAsJsonAsync("/api/tasks/bulk",
            new { taskIds = plan.Tasks.Select(task => task.TaskId), decision = "Approved" });
        bulk.EnsureSuccessStatusCode();

        var install = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(SoftwareCatalog.Git, install.SoftwareKey);
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);

        (await ReportAsync(agent, install.TaskId, "Completed", "2.45.1")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await ReportAsync(agent, install.TaskId, "Completed", "2.45.1")).StatusCode);

        // The agent claims success, but the detected version does not satisfy 20.x.
        var update = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(SoftwareCatalog.NodeJs, update.SoftwareKey);
        (await ReportAsync(agent, update.TaskId, "Completed", "18.19.0")).EnsureSuccessStatusCode();

        var detail = (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{update.TaskId}"))!;
        Assert.Equal(TaskStates.Failed, detail.Task.Status);
        Assert.Contains("Verification failed", Assert.Single(detail.Logs).Error);

        var analysis = await world.Developer.PostAsJsonAsync("/api/ai/analyze-error", new { taskId = update.TaskId });
        var advice = (await analysis.Content.ReadFromJsonAsync<ErrorAnalysisDto>())!;
        Assert.Equal("Rules", advice.Source);
        Assert.NotEmpty(advice.SuggestedSteps);

        var retry = await world.Developer.PostAsync($"/api/tasks/{update.TaskId}/retry", null);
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

        var project = (await world.Admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!;
        var node = project.Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.NodeJs);
        (await world.Admin.PutAsJsonAsync($"/api/requirements/{node.RequirementId}",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "22.x", versionRule = "Exact" })).EnsureSuccessStatusCode();

        var detail = (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{update.TaskId}"))!;
        Assert.Equal(TaskStates.AwaitingApproval, detail.Task.Status);
        Assert.False(Assert.Single(detail.Approvals).MatchesCurrentParameters);
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
    }

    private record World(HttpClient Admin, HttpClient Developer, int ProjectId);

    /// <summary>A new project with Node 20.x, Git and an npm repository, assigned to a new developer.</summary>
    private async Task<World> ArrangeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);

        var projectResponse = await admin.PostAsJsonAsync("/api/projects", new { name = $"Project {suffix}" });
        projectResponse.EnsureSuccessStatusCode();
        var projectId = (await projectResponse.Content.ReadFromJsonAsync<ProjectDetailDto>())!.ProjectId;
        (await admin.PostAsJsonAsync($"/api/projects/{projectId}/requirements",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "20.x", versionRule = "Exact" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{projectId}/requirements",
            new { softwareKey = SoftwareCatalog.Git, versionRule = "Latest" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{projectId}/repositories",
            new { name = "web", url = "https://github.com/octocat/Hello-World.git", branch = "master", dependencyType = "Npm" })).EnsureSuccessStatusCode();

        var email = $"dev-{suffix}@test.local";
        (await admin.PostAsJsonAsync("/api/developers",
            new { email, password = ApiFactory.Password, projectIds = new[] { projectId } })).EnsureSuccessStatusCode();

        return new World(admin, await _factory.SignInAsync(email), projectId);
    }

    private static async Task<string> PairingCodeAsync(HttpClient developer)
    {
        var response = await developer.PostAsync("/api/agent/pairing-code", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PairingCodeResponse>())!.Code;
    }

    private async Task<(HttpClient Agent, int DeviceId)> ConnectAsync(HttpClient developer)
    {
        var request = new RegisterDeviceRequest(await PairingCodeAsync(developer), "PC-1", "Windows 11", "1.0.0");
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/agent/register", request);
        response.EnsureSuccessStatusCode();
        var device = (await response.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;
        return (_factory.DeviceClient(device), device.DeviceId);
    }

    private static async Task UploadScanAsync(HttpClient agent, params (string Key, string? Version)[] software)
    {
        var request = new ScanUploadRequest("PC-1", "Windows 11",
            software.Select(item => new ScannedSoftware(item.Key, item.Key, item.Version)).ToList());
        (await agent.PostAsJsonAsync("/api/agent/environment/scan", request)).EnsureSuccessStatusCode();
    }

    private static async Task<PlanDto> GeneratePlanAsync(World world, int deviceId)
    {
        var response = await world.Developer.PostAsJsonAsync("/api/ai/generate-plan", new { deviceId, projectId = world.ProjectId });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlanDto>())!;
    }

    private static Task<HttpResponseMessage> ReportAsync(HttpClient agent, int taskId, string status, string version) =>
        agent.PostAsJsonAsync($"/api/agent/tasks/{taskId}/result",
            new TaskResultRequest(status, "log", null, 0, version, null, DateTime.UtcNow, DateTime.UtcNow));
}
