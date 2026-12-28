using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class GitSetupTests : IntegrationTest
{
    public GitSetupTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task A_private_ssh_repository_gets_git_setup_and_an_access_check()
    {
        var world = await ArrangeAsync();
        var repository = await AddRepositoryAsync(world, "git@github.com:octocat/Spoon-Knife.git", DependencyTypes.Pnpm, true);
        Assert.True(repository.IsPrivate);
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.50.0"));

        var plan = await GeneratePlanAsync(world, deviceId);
        var actions = plan.Tasks.Select(task => task.ActionType).ToList();
        Assert.Contains(plan.Tasks, task => task.SoftwareKey == SoftwareCatalog.Pnpm);
        Assert.Contains(TaskActions.CreateSshKey, actions);
        var check = plan.Tasks.Single(task => task.ActionType == TaskActions.CheckRepositoryAccess);
        Assert.Equal("Clone api", plan.Tasks.Single(task => task.Sequence == check.Sequence + 1).Title);

        await ApproveAllAsync(world, plan);
        var dispatched = new List<AgentTask>();
        while (await NextAsync(agent) is { } next)
        {
            dispatched.Add(next);
            var status = next.ActionType == TaskActions.CheckRepositoryAccess ? TaskStates.Failed : TaskStates.Completed;
            (await ReportAsync(agent, next.TaskId, status, "12.0.0")).EnsureSuccessStatusCode();
        }

        var identity = dispatched.Single(task => task.ActionType == TaskActions.SetGitIdentity);
        Assert.Equal(check.DeveloperEmail, identity.GitEmail);
        Assert.False(string.IsNullOrEmpty(identity.GitName));
        Assert.DoesNotContain(dispatched, task => task.ActionType == TaskActions.CloneRepository && task.Title == "Clone api");
    }

    [Fact]
    public async Task Making_a_repository_public_skips_its_git_setup()
    {
        var world = await ArrangeAsync();
        var repository = await AddRepositoryAsync(world, "https://github.com/octocat/Spoon-Knife.git", DependencyTypes.Maven, true);
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.50.0"));
        var plan = await GeneratePlanAsync(world, deviceId);
        Assert.Contains(plan.Tasks, task => task.SoftwareKey == SoftwareCatalog.Java);
        Assert.DoesNotContain(plan.Tasks, task => task.ActionType == TaskActions.CreateSshKey);

        (await world.Admin.PutAsJsonAsync($"/api/repositories/{repository.RepositoryId}",
            new { repository.Name, repository.Url, repository.Branch, repository.DependencyType, isPrivate = false })).EnsureSuccessStatusCode();

        foreach (var task in plan.Tasks.Where(task => task.ActionType is TaskActions.SetGitIdentity or TaskActions.CheckRepositoryAccess))
        {
            Assert.Equal(TaskStates.Skipped, (await TaskAsync(world, task.TaskId)).Status);
        }
    }

    [Fact]
    public async Task Unknown_dependency_types_are_refused()
    {
        var world = await ArrangeAsync();
        await AssertFieldError(await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/repositories",
            new { name = "api", url = "https://github.com/octocat/Spoon-Knife.git", dependencyType = "Cargo" }),
            HttpStatusCode.BadRequest, "dependencyType");
    }

    private static async Task<RepositoryDto> AddRepositoryAsync(World world, string url, string dependencyType, bool isPrivate)
    {
        var response = await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/repositories",
            new { name = "api", url, branch = "main", dependencyType, isPrivate });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RepositoryDto>())!;
    }

    private static async Task<AgentTask?> NextAsync(HttpClient agent)
    {
        var response = await agent.GetAsync("/api/agent/tasks/next");
        return response.StatusCode == HttpStatusCode.NoContent ? null : await response.Content.ReadFromJsonAsync<AgentTask>();
    }
}
