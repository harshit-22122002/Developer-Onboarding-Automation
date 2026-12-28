using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Tests.Integration;

public partial class OnboardingWorkflowTests
{
    [Fact]
    public async Task Deactivating_from_the_edit_form_closes_devices_and_tasks()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var developer = (await world.Admin.GetFromJsonAsync<DeveloperDto>($"/api/developers/{plan.DeveloperId}"))!;

        (await world.Admin.PutAsJsonAsync($"/api/developers/{plan.DeveloperId}",
            new { developer.Email, developer.EmployeeCode, isActive = false, developer.Revision })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Developer.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
        var task = (await world.Admin.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{plan.Tasks[0].TaskId}"))!.Task;
        Assert.Equal(TaskStates.Skipped, task.Status);
        Assert.Contains("deactivated", task.StatusNote);
    }

    [Fact]
    public async Task Changing_a_password_ends_older_sessions()
    {
        var world = await ArrangeAsync();
        var response = await world.Developer.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = ApiFactory.Password, newPassword = "Changed#Pass2026" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Developer.GetAsync("/api/auth/me")).StatusCode);
        var fresh = _factory.CreateClient();
        fresh.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("session").GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Repeated_failed_sign_ins_lock_the_account_until_an_admin_resets_it()
    {
        var world = await ArrangeAsync();
        var me = (await world.Developer.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me"))!;
        var client = _factory.CreateClient();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { me.Email, password = "Wrong#Pass1" })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { me.Email, password = ApiFactory.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { email = "missing@test.local", password = "Wrong#Pass1" })).StatusCode);

        var developer = (await world.Admin.GetFromJsonAsync<DeveloperDto>($"/api/developers/{me.DeveloperId}"))!;
        (await world.Admin.PutAsJsonAsync($"/api/developers/{me.DeveloperId}",
            new { developer.Email, developer.EmployeeCode, isActive = true, newPassword = "Reset#Pass2026" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await world.Developer.GetAsync("/api/auth/me")).StatusCode);
        await _factory.SignInAsync(me.Email, "Reset#Pass2026");
    }

    [Fact]
    public async Task Validation_errors_name_their_field()
    {
        var world = await ArrangeAsync();

        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/developers", new { email = "a@b", password = ApiFactory.Password }), HttpStatusCode.BadRequest, "email");
        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/developers", new { email = "weak@test.local", password = "password" }), HttpStatusCode.BadRequest, "password");
        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/developers", new { email = ApiFactory.AdminEmail, password = ApiFactory.Password }), HttpStatusCode.Conflict, "email");
        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/projects", new { name = "" }), HttpStatusCode.BadRequest, "name");
        await AssertFieldError(await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/repositories",
            new { name = "x", url = "https://user:pw@github.com/a/b" }), HttpStatusCode.BadRequest, "url");
        await AssertFieldError(await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/repositories",
            new { name = "x", url = "https://github.com/a/b", dependencyType = "Npm", workingFolder = "../up" }), HttpStatusCode.BadRequest, "workingFolder");
        await AssertFieldError(await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/requirements",
            new { softwareKey = SoftwareCatalog.Python, requiredVersion = "3.x.1" }), HttpStatusCode.BadRequest, "requiredVersion");
        await AssertFieldError(await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/requirements",
            new { softwareKey = SoftwareCatalog.DotNetSdk, requiredVersion = "99" }), HttpStatusCode.BadRequest, "requiredVersion");
        await AssertFieldError(await world.Admin.GetAsync("/api/tasks?status=Bogus"), HttpStatusCode.BadRequest, "status");

        var options = await _factory.CreateClient().GetFromJsonAsync<RegistrationOptions>("/api/auth/registration");
        Assert.Equal(options!.AllowedDomains.Count > 0, options.Enabled);
    }

    [Fact]
    public async Task New_requirements_outdate_plans_and_unchanged_saves_do_not()
    {
        var (world, _, _, plan) = await PlanAsync();
        var repository = (await DetailAsync(world)).Repositories[0];
        var clone = plan.Tasks.Single(task => task.ActionType == TaskActions.CloneRepository);

        (await world.Admin.PutAsJsonAsync($"/api/repositories/{repository.RepositoryId}",
            new { repository.Name, repository.Url, repository.Branch, repository.DependencyType, repository.Revision })).EnsureSuccessStatusCode();
        Assert.Equal(TaskStates.AwaitingApproval, (await TaskAsync(world, clone.TaskId)).Status);
        Assert.Null(Assert.Single((await world.Developer.GetFromJsonAsync<List<PlanDto>>("/api/plans"))!).OutdatedReason);

        (await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/requirements",
            new { softwareKey = SoftwareCatalog.VsCode, versionRule = "Latest" })).EnsureSuccessStatusCode();
        Assert.Contains("Visual Studio Code", Assert.Single((await world.Developer.GetFromJsonAsync<List<PlanDto>>("/api/plans"))!).OutdatedReason);

        var added = (await DetailAsync(world)).Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.VsCode);
        (await world.Admin.DeleteAsync($"/api/requirements/{added.RequirementId}")).EnsureSuccessStatusCode();
        Assert.Contains("removed", Assert.Single((await world.Developer.GetFromJsonAsync<List<PlanDto>>("/api/plans"))!).OutdatedReason);
        Assert.Equal(1, (await world.Developer.GetFromJsonAsync<DeveloperDashboardDto>("/api/dashboard/developer"))!.OutdatedPlans);
    }

    [Fact]
    public async Task A_lowered_requirement_that_is_already_met_completes_its_task()
    {
        var (world, _, _, plan) = await PlanAsync();
        var node = (await DetailAsync(world)).Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.NodeJs);
        (await world.Admin.PutAsJsonAsync($"/api/requirements/{node.RequirementId}",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "18.x", versionRule = "Exact" })).EnsureSuccessStatusCode();

        var task = await TaskAsync(world, plan.Tasks.Single(item => item.SoftwareKey == SoftwareCatalog.NodeJs).TaskId);
        Assert.Equal(TaskStates.Completed, task.Status);
        Assert.Contains("Already met", task.StatusNote);
    }

    [Fact]
    public async Task Incompatible_versions_across_projects_are_reported()
    {
        var world = await ArrangeAsync();
        var developerId = (await world.Developer.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me"))!.DeveloperId;
        var other = await CreateProjectAsync(world.Admin, $"Other {Guid.NewGuid():N}");
        (await world.Admin.PostAsJsonAsync($"/api/projects/{other.ProjectId}/requirements",
            new { softwareKey = SoftwareCatalog.NodeJs, requiredVersion = "22.x", versionRule = "Exact" })).EnsureSuccessStatusCode();

        var response = await world.Admin.PostAsync($"/api/projects/{other.ProjectId}/developers/{developerId}", null);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("Node.js conflict", body.GetProperty("warnings")[0].GetString());
        Assert.NotEmpty((await DetailAsync(world)).Warnings!);
    }

    [Fact]
    public async Task Project_folders_are_stable_and_never_reused()
    {
        var (world, _, _, _) = await PlanAsync();
        var project = await DetailAsync(world);
        var renamed = await world.Admin.PutAsJsonAsync($"/api/projects/{project.ProjectId}", new { name = $"Renamed {Guid.NewGuid():N}" });
        Assert.Equal(project.FolderName, (await renamed.Content.ReadFromJsonAsync<ProjectDetailDto>())!.FolderName);

        var replacement = await CreateProjectAsync(world.Admin, project.Name);
        Assert.NotEqual(project.FolderName, replacement.FolderName);

        var reserved = await CreateProjectAsync(world.Admin, "CON");
        Assert.Equal("CON-folder", reserved.FolderName);
    }

    [Fact]
    public async Task Duplicate_repositories_and_stale_edits_are_refused()
    {
        var world = await ArrangeAsync();
        await AssertFieldError(await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/repositories",
            new { name = "copy", url = "git@github.com:octocat/hello-world", branch = "master" }), HttpStatusCode.Conflict, "url");

        var project = await DetailAsync(world);
        (await world.Admin.PutAsJsonAsync($"/api/projects/{project.ProjectId}", new { project.Name, description = "first", project.Revision })).EnsureSuccessStatusCode();
        var stale = await world.Admin.PutAsJsonAsync($"/api/projects/{project.ProjectId}", new { project.Name, description = "second", project.Revision });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("first", (await DetailAsync(world)).Description);
    }

    [Fact]
    public async Task Pairing_the_same_computer_again_needs_replacement()
    {
        var world = await ArrangeAsync();
        var (oldAgent, _) = await ConnectAsync(world.Developer);
        var client = _factory.CreateClient();
        var request = new RegisterDeviceRequest(await PairingCodeAsync(world.Developer), "PC-1", "Windows 11", "1.0.0");

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/agent/register", request)).StatusCode);
        (await client.PostAsJsonAsync("/api/agent/register", request with { ReplaceExisting = true })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldAgent.GetAsync("/api/agent/tasks/next")).StatusCode);

        var code = await PairingCodeAsync(world.Developer);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(index =>
            _factory.CreateClient().PostAsJsonAsync("/api/agent/register", new RegisterDeviceRequest(code, $"RACE-{index}", "Windows 11", "1.0.0"))));
        Assert.Single(results, result => result.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Scans_expire_and_offline_computers_cannot_be_scanned()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        (await world.Developer.PostAsync($"/api/agent/devices/{deviceId}/scan-request", null)).EnsureSuccessStatusCode();

        await DatabaseAsync(async db =>
        {
            (await db.Devices.SingleAsync(item => item.DeviceId == deviceId)).ScanRequestedAt = DateTime.UtcNow.AddMinutes(-10);
            (await db.EnvironmentScans.SingleAsync(item => item.DeviceId == deviceId)).ScannedAt = DateTime.UtcNow.AddDays(-2);
            (await db.AgentConnections.SingleAsync(item => item.DeviceId == deviceId)).LastHeartbeat = DateTime.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
        });

        var device = Assert.Single((await world.Developer.GetFromJsonAsync<List<DeviceDto>>("/api/agent/devices"))!);
        Assert.False(device.ScanRequested);
        Assert.True(device.ScanExpired);
        Assert.True(device.ScanIsStale);
        Assert.Equal(HttpStatusCode.Conflict, (await world.Developer.PostAsync($"/api/agent/devices/{deviceId}/scan-request", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await world.Developer.PostAsJsonAsync("/api/ai/generate-plan", new { deviceId, projectId = world.ProjectId })).StatusCode);
    }

    [Fact]
    public async Task Unknown_scan_results_leave_other_tasks_in_the_plan()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        (await agent.PostAsJsonAsync("/api/agent/environment/scan", new ScanUploadRequest("PC-1", "Windows 11",
            new List<ScannedSoftware> { new("nodejs", "Node.js", null, Unknown: true), new("git", "Git", "2.45.1") }))).EnsureSuccessStatusCode();

        var plan = await GeneratePlanAsync(world, deviceId);
        Assert.DoesNotContain(plan.Tasks, task => task.SoftwareKey == SoftwareCatalog.NodeJs);
        Assert.Contains(plan.Tasks, task => task.ActionType == TaskActions.CloneRepository);
        Assert.Contains("Repair the install", plan.Summary);
        Assert.Contains(plan.Warnings!, warning => warning.Contains("Node.js"));
    }

    [Fact]
    public async Task Prerequisite_tools_are_added_and_rejecting_them_skips_dependents()
    {
        var world = await ArrangeAsync();
        var project = await DetailAsync(world);
        (await world.Admin.DeleteAsync($"/api/requirements/{project.Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.Git).RequirementId}")).EnsureSuccessStatusCode();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", null));

        var plan = await GeneratePlanAsync(world, deviceId);
        var git = plan.Tasks.Single(task => task.SoftwareKey == SoftwareCatalog.Git);
        var clone = plan.Tasks.Single(task => task.ActionType == TaskActions.CloneRepository);
        var install = plan.Tasks.Single(task => task.ActionType == TaskActions.InstallDependencies);

        (await world.Developer.PostAsJsonAsync($"/api/tasks/{git.TaskId}/reject", new { })).EnsureSuccessStatusCode();
        Assert.Equal(TaskStates.Skipped, (await TaskAsync(world, clone.TaskId)).Status);
        Assert.Equal(TaskStates.Skipped, (await TaskAsync(world, install.TaskId)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await world.Developer.PostAsync($"/api/tasks/{clone.TaskId}/retry", null)).StatusCode);

        (await world.Developer.PostAsJsonAsync($"/api/tasks/{git.TaskId}/approve", new { })).EnsureSuccessStatusCode();
        Assert.Equal(TaskStates.AwaitingApproval, (await TaskAsync(world, clone.TaskId)).Status);
        Assert.Equal(TaskStates.AwaitingApproval, (await TaskAsync(world, install.TaskId)).Status);
    }

    [Fact]
    public async Task Failed_verification_runs_again_after_a_successful_retry()
    {
        var world = await ArrangeAsync();
        var repository = (await DetailAsync(world)).Repositories[0];
        (await world.Admin.DeleteAsync($"/api/repositories/{repository.RepositoryId}")).EnsureSuccessStatusCode();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "18.19.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        (await world.Developer.PostAsJsonAsync("/api/tasks/bulk", new { taskIds = plan.Tasks.Select(task => task.TaskId), decision = "Approved" })).EnsureSuccessStatusCode();

        var update = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        (await ReportAsync(agent, update.TaskId, "Failed", "")).EnsureSuccessStatusCode();
        var verify = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        Assert.Equal(TaskActions.VerifyEnvironment, verify.ActionType);
        (await ReportAsync(agent, verify.TaskId, "Completed", "")).EnsureSuccessStatusCode();
        Assert.Equal(TaskStates.Failed, (await TaskAsync(world, verify.TaskId)).Status);

        (await world.Developer.PostAsync($"/api/tasks/{update.TaskId}/retry", null)).EnsureSuccessStatusCode();
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{update.TaskId}/approve", new { })).EnsureSuccessStatusCode();
        Assert.Equal(update.TaskId, (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!.TaskId);
        (await ReportAsync(agent, update.TaskId, "Completed", "20.11.0")).EnsureSuccessStatusCode();

        Assert.Equal(verify.TaskId, (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!.TaskId);
    }

    [Fact]
    public async Task A_plan_is_not_saved_when_the_project_changes_meanwhile()
    {
        var world = await ArrangeAsync();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "18.19.0"), ("git", "2.45.1"));
        _factory.Gemini.During = async () => (await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/requirements",
            new { softwareKey = SoftwareCatalog.VsCode, versionRule = "Latest" })).EnsureSuccessStatusCode();

        var response = await world.Developer.PostAsJsonAsync("/api/ai/generate-plan", new { deviceId, projectId = world.ProjectId });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty((await world.Developer.GetFromJsonAsync<List<PlanDto>>("/api/plans"))!);
    }

    [Fact]
    public async Task Old_approvals_expire()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var taskId = plan.Tasks[0].TaskId;
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).EnsureSuccessStatusCode();
        await DatabaseAsync(async db =>
        {
            (await db.TaskApprovals.SingleAsync(item => item.TaskId == taskId)).DecidedAt = DateTime.UtcNow.AddDays(-2);
            await db.SaveChangesAsync();
        });

        Assert.Equal(HttpStatusCode.NoContent, (await agent.GetAsync("/api/agent/tasks/next")).StatusCode);
        var task = await TaskAsync(world, taskId);
        Assert.Equal(TaskStates.AwaitingApproval, task.Status);
        Assert.Contains("expired", task.StatusNote);
    }

    [Fact]
    public async Task Working_folder_reaches_the_agent()
    {
        var world = await ArrangeAsync();
        var repository = (await DetailAsync(world)).Repositories[0];
        (await world.Admin.PutAsJsonAsync($"/api/repositories/{repository.RepositoryId}",
            new { repository.Name, repository.Url, repository.Branch, repository.DependencyType, workingFolder = @"src\web\" })).EnsureSuccessStatusCode();
        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        (await world.Developer.PostAsJsonAsync("/api/tasks/bulk", new { taskIds = plan.Tasks.Select(task => task.TaskId), decision = "Approved" })).EnsureSuccessStatusCode();

        var clone = (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!;
        (await ReportAsync(agent, clone.TaskId, "Completed", "")).EnsureSuccessStatusCode();
        Assert.Equal("src/web", (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!.WorkingFolder);
    }

    [Fact]
    public async Task Env_conflicts_can_be_overwritten_and_removed_variables_are_cleaned_up()
    {
        var world = await ArrangeAsync();
        var path = $"/api/projects/{world.ProjectId}/environment-variables/import";
        await AssertFieldError(await world.Admin.PostAsJsonAsync(path, new { variables = new[] { new { name = "A", value = "1" }, new { name = "a", value = "2" } } }),
            HttpStatusCode.BadRequest, "variables");
        Assert.Empty((await DetailAsync(world)).EnvironmentVariables);

        var imported = await world.Admin.PostAsJsonAsync(path, new { variables = new[] { new { name = "PORT", value = "3000" } } });
        imported.EnsureSuccessStatusCode();
        var variable = Assert.Single((await imported.Content.ReadFromJsonAsync<List<EnvironmentVariableDto>>())!);

        var (agent, deviceId) = await ConnectAsync(world.Developer);
        await UploadScanAsync(agent, ("nodejs", "20.11.0"), ("git", "2.45.1"));
        var plan = await GeneratePlanAsync(world, deviceId);
        var clone = plan.Tasks.Single(task => task.ActionType == TaskActions.CloneRepository);
        var env = plan.Tasks.Single(task => task.ActionType == TaskActions.WriteEnvFile);
        (await world.Developer.PostAsJsonAsync("/api/tasks/bulk", new { taskIds = new[] { clone.TaskId, env.TaskId }, decision = "Approved" })).EnsureSuccessStatusCode();

        await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next");
        (await ReportAsync(agent, clone.TaskId, "Completed", "")).EnsureSuccessStatusCode();
        await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next");
        (await agent.PostAsJsonAsync($"/api/agent/tasks/{env.TaskId}/result",
            new TaskResultRequest("Failed", "", "conflict", EnvConflict.ExitCode, null, null, DateTime.UtcNow, DateTime.UtcNow))).EnsureSuccessStatusCode();
        Assert.True((await TaskAsync(world, env.TaskId)).CanOverwriteLocalValues);

        (await world.Developer.PostAsJsonAsync($"/api/tasks/{env.TaskId}/retry", new RetryRequest(true))).EnsureSuccessStatusCode();
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{env.TaskId}/approve", new { })).EnsureSuccessStatusCode();
        Assert.True((await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!.OverwriteLocalValues);
        (await ReportAsync(agent, env.TaskId, "Completed", "")).EnsureSuccessStatusCode();

        (await world.Admin.DeleteAsync($"/api/environment-variables/{variable.EnvironmentVariableId}")).EnsureSuccessStatusCode();
        var next = await GeneratePlanAsync(world, deviceId);
        var cleanUp = next.Tasks.Single(task => task.ActionType == TaskActions.WriteEnvFile);
        Assert.StartsWith("Remove project variables", cleanUp.Title);
    }

    [Fact]
    public async Task Error_analysis_is_reused()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var taskId = plan.Tasks[0].TaskId;
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).EnsureSuccessStatusCode();
        await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next");
        (await ReportAsync(agent, taskId, "Failed", "")).EnsureSuccessStatusCode();

        try
        {
            _factory.Gemini.Response = """{"possibleCause":"First cause","suggestedSteps":["Try again"]}""";
            (await world.Developer.PostAsJsonAsync("/api/ai/analyze-error", new { taskId })).EnsureSuccessStatusCode();
            _factory.Gemini.Response = """{"possibleCause":"Second cause","suggestedSteps":["Try again"]}""";
            var again = await world.Developer.PostAsJsonAsync("/api/ai/analyze-error", new { taskId });
            Assert.Equal("First cause", (await again.Content.ReadFromJsonAsync<ErrorAnalysisDto>())!.PossibleCause);
        }
        finally
        {
            _factory.Gemini.Response = null;
        }
    }

    private static async Task<TaskDto> TaskAsync(World world, int taskId) =>
        (await world.Developer.GetFromJsonAsync<TaskDetailDto>($"/api/tasks/{taskId}"))!.Task;

    private static async Task<ProjectDetailDto> CreateProjectAsync(HttpClient admin, string name)
    {
        var response = await admin.PostAsJsonAsync("/api/projects", new { name });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectDetailDto>())!;
    }

    private static async Task AssertFieldError(HttpResponseMessage response, HttpStatusCode status, string field)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {status} but got {response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        Assert.True(document.RootElement.GetProperty("errors").TryGetProperty(field, out _), $"No error for {field}: {text}");
    }
}
