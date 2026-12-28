using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class EnvironmentVariableTests(ApiFactory factory) : IntegrationTest(factory)
{
    [Fact]
    public async Task Environment_variables_reach_the_agent_after_approval()
    {
        var world = await ArrangeAsync();
        var path = $"/api/projects/{world.ProjectId}/environment-variables";
        const string secret = "sample-value-123";

        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.PostAsJsonAsync(path, new { name = "API_KEY", value = secret })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await world.Admin.PostAsJsonAsync(path, new { name = "1BAD", value = secret })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await world.Admin.PostAsJsonAsync(path, new { name = "API_KEY", value = "a\nB=c" })).StatusCode);

        var created = await world.Admin.PostAsJsonAsync(path, new { name = "API_KEY", value = secret });
        created.EnsureSuccessStatusCode();
        var variable = (await created.Content.ReadFromJsonAsync<EnvironmentVariableDto>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await world.Admin.PostAsJsonAsync(path, new { name = "API_KEY", value = "other" })).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().EnvironmentVariables
                .SingleAsync(item => item.EnvironmentVariableId == variable.EnvironmentVariableId);
            Assert.DoesNotContain(secret, stored.ProtectedValue);
        }

        var adminView = (await world.Admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!;
        Assert.Null(Assert.Single(adminView.EnvironmentVariables).Value);
        var revealed = await world.Admin.PostAsync($"/api/environment-variables/{variable.EnvironmentVariableId}/reveal", null);
        Assert.Equal(secret, (await revealed.Content.ReadFromJsonAsync<EnvironmentVariableDto>())!.Value);
        var developerView = (await world.Developer.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!;
        Assert.Null(Assert.Single(developerView.EnvironmentVariables).Value);

        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        Assert.Equal(
            new[] { TaskActions.CloneRepository, TaskActions.WriteEnvFile, TaskActions.InstallDependencies, TaskActions.VerifyEnvironment },
            plan.Tasks.Select(task => task.ActionType));
        Assert.DoesNotContain(plan.Tasks, task => task.Description.Contains(secret) || task.Title.Contains(secret));

        (await world.Developer.PostAsJsonAsync("/api/tasks/bulk",
            new { taskIds = plan.Tasks.Select(task => task.TaskId), decision = "Approved" })).EnsureSuccessStatusCode();

        var clone = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Null(clone.EnvironmentVariables);
        (await ReportAsync(agent, clone.TaskId, "Completed", "")).EnsureSuccessStatusCode();

        var envTask = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(TaskActions.WriteEnvFile, envTask.ActionType);
        Assert.Equal("web", envTask.RepositoryFolder);
        Assert.Equal(new EnvVariable("API_KEY", secret), Assert.Single(envTask.EnvironmentVariables!));
        (await ReportAsync(agent, envTask.TaskId, "Completed", "")).EnsureSuccessStatusCode();

        var next = await GeneratePlanAsync(world, deviceId);
        var nextEnvTask = next.Tasks.Single(task => task.ActionType == TaskActions.WriteEnvFile);
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{nextEnvTask.TaskId}/approve", new { })).EnsureSuccessStatusCode();
        (await world.Admin.PutAsJsonAsync($"/api/environment-variables/{variable.EnvironmentVariableId}",
            new { name = "API_KEY", value = "changed" })).EnsureSuccessStatusCode();

        var detail = (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{nextEnvTask.TaskId}"))!;
        Assert.Equal(TaskStates.Skipped, detail.Task.Status);

        (await world.Admin.DeleteAsync($"/api/environment-variables/{variable.EnvironmentVariableId}")).EnsureSuccessStatusCode();
        Assert.Empty((await world.Admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!.EnvironmentVariables);
    }

    [Fact]
    public async Task Projects_without_repositories_get_their_env_file_in_the_project_folder()
    {
        var world = await ArrangeAsync();
        var project = (await world.Admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{world.ProjectId}"))!;
        (await world.Admin.DeleteAsync($"/api/repositories/{project.Repositories[0].RepositoryId}")).EnsureSuccessStatusCode();
        (await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/environment-variables",
            new { name = "PORT", value = "3000" })).EnsureSuccessStatusCode();

        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        var envTask = plan.Tasks.Single(task => task.ActionType == TaskActions.WriteEnvFile);
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{envTask.TaskId}/approve", new { })).EnsureSuccessStatusCode();

        var claimed = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(InputRules.ToFolderName(project.Name), claimed.ProjectFolder);
        Assert.Null(claimed.RepositoryFolder);
        Assert.Equal("PORT", Assert.Single(claimed.EnvironmentVariables!).Name);
    }
}
