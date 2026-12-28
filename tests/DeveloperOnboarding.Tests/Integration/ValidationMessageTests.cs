using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class ValidationMessageTests(ApiFactory factory) : IntegrationTest(factory)
{
    [Theory]
    [InlineData("fullName")]
    [InlineData("jobTitle")]
    [InlineData("department")]
    [InlineData("employmentType")]
    [InlineData("startDate")]
    public async Task Core_developer_details_are_required_and_cannot_be_cleared(string field)
    {
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        var email = $"core-{Guid.NewGuid():N}@test.local";
        await AssertFieldError(await admin.PostAsJsonAsync("/api/developers", ApiFactory.NewDeveloper(email, (field, null))), HttpStatusCode.BadRequest, field);

        var created = (await (await admin.PostAsJsonAsync("/api/developers", ApiFactory.NewDeveloper(email))).Content.ReadFromJsonAsync<DeveloperDto>())!;
        var update = new Dictionary<string, object?> { ["email"] = email, ["employeeCode"] = created.EmployeeCode, ["isActive"] = true, [field] = "" };
        await AssertFieldError(await admin.PutAsJsonAsync($"/api/developers/{created.DeveloperId}", update), HttpStatusCode.BadRequest, field);

        update.Remove(field);
        var kept = (await (await admin.PutAsJsonAsync($"/api/developers/{created.DeveloperId}", update)).Content.ReadFromJsonAsync<DeveloperDto>())!;
        Assert.Equal("Test Developer", kept.FullName);
        Assert.Equal(created.Profile, kept.Profile);
    }

    [Theory]
    [InlineData("phoneNumber", "((1234567))")]
    [InlineData("phoneNumber", "123--45678")]
    [InlineData("fullName", "...")]
    [InlineData("fullName", "Asha2")]
    [InlineData("jobTitle", "---")]
    [InlineData("email", "a,b@test.local")]
    [InlineData("email", "<a>@test.local")]
    [InlineData("managerEmail", "a..b@test.local")]
    public async Task Malformed_developer_details_are_rejected(string field, string value)
    {
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        var body = ApiFactory.NewDeveloper($"form-{Guid.NewGuid():N}@test.local", (field, value));
        await AssertFieldError(await admin.PostAsJsonAsync("/api/developers", body), HttpStatusCode.BadRequest, field);
    }

    [Fact]
    public async Task Validation_messages_are_readable()
    {
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        Assert.True(ValidEmailAttribute.IsValidAddress("o'neil+dev@mail.company.co.in"));

        var line = await admin.PostAsJsonAsync("/api/developers", ApiFactory.NewDeveloper("line@test.local", ("jobTitle", "a\nb")));
        Assert.Equal("Job title cannot contain line breaks or control characters.", await MessageAsync(line));

        var wrongType = await admin.PostAsJsonAsync("/api/developers", ApiFactory.NewDeveloper("type@test.local", ("projectIds", "x")));
        Assert.Equal("Check the value for project ids.", await MessageAsync(wrongType));

        var broken = await admin.PostAsync("/api/developers", new StringContent("{bad", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
        Assert.StartsWith("The request could not be read.", await MessageAsync(broken));

        var agent = await _factory.CreateClient().PostAsJsonAsync("/api/agent/register", new { });
        Assert.DoesNotContain("field is required", await agent.Content.ReadAsStringAsync());

        await AssertFieldError(await admin.GetAsync("/api/emails?status=bogus"), HttpStatusCode.BadRequest, "status");
        await AssertFieldError(await admin.PostAsJsonAsync("/api/projects", new { name = "!!!" }), HttpStatusCode.BadRequest, "name");
    }

    [Fact]
    public async Task Task_results_need_ordered_times()
    {
        var (world, agent, _, plan) = await PlanAsync();
        var taskId = plan.Tasks[0].TaskId;
        (await world.Developer.PostAsJsonAsync($"/api/tasks/{taskId}/approve", new { })).EnsureSuccessStatusCode();
        Assert.Equal(taskId, (await agent.GetFromJsonAsync<AgentTask>("/api/agent/tasks/next"))!.TaskId);
        var now = DateTime.UtcNow;

        await AssertFieldError(await agent.PostAsJsonAsync($"/api/agent/tasks/{taskId}/result",
            new TaskResultRequest("Failed", "", null, 1, null, null, default, now)), HttpStatusCode.BadRequest, "startedAt");
        await AssertFieldError(await agent.PostAsJsonAsync($"/api/agent/tasks/{taskId}/result",
            new TaskResultRequest("Failed", "", null, 1, null, null, now, now.AddMinutes(-1))), HttpStatusCode.BadRequest, "completedAt");
        (await ReportAsync(agent, taskId, "Failed", "")).EnsureSuccessStatusCode();
    }

    private static async Task<string?> MessageAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
}
