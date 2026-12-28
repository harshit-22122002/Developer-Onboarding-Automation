using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "API";
}

/// <summary>Shared setup for tests that drive the API. Each test creates its own project and developer.</summary>
public abstract class IntegrationTest : IDisposable
{
    protected readonly ApiFactory _factory;

    protected IntegrationTest(ApiFactory factory)
    {
        _factory = factory;
    }

    public void Dispose()
    {
        _factory.Gemini.Response = null;
        _factory.Gemini.During = null;
        _factory.Mail.Result = new DeliveryResult(true);
        GC.SuppressFinalize(this);
    }

    protected record World(HttpClient Admin, HttpClient Developer, int ProjectId);

    /// <summary>A new project with Node 20.x, Git and an npm repository, assigned to a new developer.</summary>
    protected async Task<World> ArrangeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);

        var projectId = (await CreateProjectAsync(admin, $"Project {suffix}")).ProjectId;
        (await admin.PostAsJsonAsync($"/api/projects/{projectId}/requirements",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "20.x", versionRule = "Exact" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{projectId}/requirements",
            new { softwareKey = SoftwareCatalog.Git, versionRule = "Latest" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/projects/{projectId}/repositories",
            new { name = "web", url = "https://github.com/octocat/Hello-World.git", branch = "master", dependencyType = "Npm" })).EnsureSuccessStatusCode();

        var email = $"dev-{suffix}@test.local";
        (await admin.PostAsJsonAsync("/api/developers",
            ApiFactory.NewDeveloper(email, ("projectIds", new[] { projectId })))).EnsureSuccessStatusCode();

        return new World(admin, await _factory.SignInAsync(email), projectId);
    }

    /// <summary>Node 18 and no Git, so the plan updates Node, installs Git, clones, installs dependencies and verifies.</summary>
    protected async Task<(World World, HttpClient Agent, int DeviceId, PlanDto Plan)> PlanAsync()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "18.19.0"), ("git", null));
        return (world, agent, deviceId, await GeneratePlanAsync(world, deviceId));
    }

    protected static async Task<string> PairingCodeAsync(HttpClient developer)
    {
        var response = await developer.PostAsync("/api/agent/pairing-code", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PairingCodeResponse>())!.Code;
    }

    protected async Task<(HttpClient Agent, int DeviceId)> ConnectAsync(HttpClient developer)
    {
        var request = new RegisterDeviceRequest(await PairingCodeAsync(developer), "PC-1", "Windows 11", "1.0.0");
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/agent/register", request);
        response.EnsureSuccessStatusCode();
        var device = (await response.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;
        return (_factory.DeviceClient(device), device.DeviceId);
    }

    protected static async Task UploadScanAsync(HttpClient agent, params (string Key, string? Version)[] software)
    {
        var request = new ScanUploadRequest("PC-1", "Windows 11",
            software.Select(item => new ScannedSoftware(item.Key, item.Key, item.Version)).ToList());
        (await agent.PostAsJsonAsync("/api/agent/environment/scan", request)).EnsureSuccessStatusCode();
    }

    protected static async Task<PlanDto> GeneratePlanAsync(World world, int deviceId)
    {
        var response = await world.Developer.PostAsJsonAsync("/api/ai/generate-plan", new { deviceId, projectId = world.ProjectId });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlanDto>())!;
    }

    protected static async Task ApproveAllAsync(World world, PlanDto plan) =>
        (await world.Developer.PostAsJsonAsync("/api/tasks/bulk",
            new { taskIds = plan.Tasks.Select(task => task.TaskId), decision = "Approved" })).EnsureSuccessStatusCode();

    protected static Task<HttpResponseMessage> ReportAsync(HttpClient agent, int taskId, string status, string version) =>
        agent.PostAsJsonAsync($"/api/agent/tasks/{taskId}/result",
            new TaskResultRequest(status, "log", null, 0, version, null, DateTime.UtcNow, DateTime.UtcNow));

    protected static async Task<ProjectDetailDto> DetailAsync(World world) =>
        (await world.Admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!;

    protected static async Task<TaskDto> TaskAsync(World world, int taskId) =>
        (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{taskId}"))!.Task;

    protected static async Task<ProjectDetailDto> CreateProjectAsync(HttpClient admin, string name)
    {
        var response = await admin.PostAsJsonAsync("/api/projects", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectDetailDto>())!;
    }

    protected async Task DatabaseAsync(Func<AppDbContext, Task> work)
    {
        using var scope = _factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    protected static async Task AssertFieldError(HttpResponseMessage response, HttpStatusCode status, string field)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {status} but got {response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        Assert.True(document.RootElement.GetProperty("errors").TryGetProperty(field, out _), $"No error for {field}: {text}");
    }
}
