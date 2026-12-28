using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class RestartResumeTests : IntegrationTest
{
    public RestartResumeTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task An_installation_that_needs_a_restart_continues_once_afterwards()
    {
        var (world, agent, _, plan) = await PlanAsync();
        await ApproveAllAsync(world, plan);
        var install = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        var finished = DateTime.UtcNow;

        await ReportRestartAsync(agent, install.TaskId, finished);
        Assert.Equal(OnboardingTask.RestartNote, (await TaskAsync(world, install.TaskId)).StatusNote);
        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);

        Assert.Equal(new ResumeResponse(0, true), await ResumeAsync(agent, finished.AddHours(-1)));
        Assert.Equal(new ResumeResponse(1, false), await ResumeAsync(agent, finished.AddMinutes(1)));

        var again = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(install.TaskId, again.TaskId);
        await ReportRestartAsync(agent, again.TaskId, DateTime.UtcNow);
        Assert.Null((await TaskAsync(world, again.TaskId)).StatusNote);
        Assert.Equal(new ResumeResponse(0, false), await ResumeAsync(agent, DateTime.UtcNow.AddMinutes(1)));
    }

    [Fact]
    public async Task The_installer_is_offered_only_when_it_was_built()
    {
        var world = await ArrangeAsync();
        var package = await world.Developer.GetFromJsonAsync<AgentPackageDto>("/api/agent/installer");
        Assert.False(package!.Available);
        Assert.Equal(HttpStatusCode.NotFound, (await world.Developer.GetAsync("/api/agent/installer/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync("/api/agent/installer/download")).StatusCode);
    }

    private static async Task ReportRestartAsync(HttpClient agent, int taskId, DateTime finished) =>
        (await agent.PostAsJsonAsync($"/api/agent/tasks/{taskId}/result",
            new TaskResultRequest(TaskStates.Failed, "log", "needs a restart", 3010, null, null, finished, finished, true))).EnsureSuccessStatusCode();

    private static async Task<ResumeResponse> ResumeAsync(HttpClient agent, DateTime bootedAt) =>
        (await (await agent.PostAsJsonAsync("/api/agent/tasks/resume", new ResumeRequest(bootedAt))).Content.ReadFromJsonAsync<ResumeResponse>())!;
}
