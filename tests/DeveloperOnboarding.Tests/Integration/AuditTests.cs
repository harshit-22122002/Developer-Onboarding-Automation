using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AuditTests : IntegrationTest
{
    public AuditTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Changes_are_recorded_with_their_author_and_fields()
    {
        var world = await ArrangeAsync();
        var project = await DetailAsync(world);
        (await world.Admin.PutAsJsonAsync($"/api/projects/{world.ProjectId}", new { project.Name, description = "Changed" })).EnsureSuccessStatusCode();

        var page = await world.Admin.GetFromJsonAsync<AuditPageDto>($"/api/audit?type=Project&search={Uri.EscapeDataString(project.Name)}");
        Assert.Contains(page!.Entries, entry => entry.Action == AuditEntry.Created && entry.EntityId == world.ProjectId.ToString()
            && entry.Actor == ApiFactory.AdminEmail);
        var update = Assert.Single(page.Entries, entry => entry.Action == AuditEntry.Updated);
        var change = Assert.Single(update.Changes);
        Assert.Equal(("Description", "Changed"), (change.Field, change.After));
    }

    [Fact]
    public async Task Secrets_are_hidden_and_viewing_them_is_recorded()
    {
        const string secret = "audit-secret-value";
        var world = await ArrangeAsync();
        var name = $"SECRET_{Guid.NewGuid():N}"[..20];
        var created = await world.Admin.PostAsJsonAsync($"/api/projects/{world.ProjectId}/environment-variables", new { name, value = secret });
        var variable = (await created.Content.ReadFromJsonAsync<EnvironmentVariableDto>())!;
        (await world.Admin.PutAsJsonAsync($"/api/environment-variables/{variable.EnvironmentVariableId}", new { name = name + "2", value = secret }))
            .EnsureSuccessStatusCode();
        var renamed = await world.Admin.GetFromJsonAsync<AuditPageDto>($"/api/audit?search={name}");
        Assert.DoesNotContain(renamed!.Entries.SelectMany(entry => entry.Changes), change => change.Field == "Value");
        (await world.Admin.PutAsJsonAsync($"/api/environment-variables/{variable.EnvironmentVariableId}", new { name = name + "2", value = secret + "2" }))
            .EnsureSuccessStatusCode();
        (await world.Admin.PostAsync($"/api/environment-variables/{variable.EnvironmentVariableId}/reveal", null)).EnsureSuccessStatusCode();

        var body = await world.Admin.GetStringAsync($"/api/audit?search={name}");
        Assert.DoesNotContain(secret, body);
        var page = await world.Admin.GetFromJsonAsync<AuditPageDto>($"/api/audit?search={name}");
        Assert.Equal([AuditEntry.Viewed, AuditEntry.Updated, AuditEntry.Updated, AuditEntry.Created], page!.Entries.Select(entry => entry.Action));
    }

    [Fact]
    public async Task Only_administrators_can_read_the_audit_log()
    {
        var world = await ArrangeAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.GetAsync("/api/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.PostAsync("/api/environment-variables/1/reveal", null)).StatusCode);
        await AssertFieldError(await world.Admin.GetAsync("/api/audit?type=Nope"), HttpStatusCode.BadRequest, "type");
    }

    [Fact]
    public async Task Deleting_a_project_records_cascaded_rows_and_readable_names()
    {
        var world = await ArrangeAsync();
        var extra = await CreateProjectAsync(world.Admin, $"Audit delete {Guid.NewGuid():N}"[..24]);
        (await world.Admin.PostAsJsonAsync($"/api/projects/{extra.ProjectId}/repositories",
            new { name = "docs", url = "https://github.com/octocat/Hello-World.git", branch = "main", dependencyType = "None" })).EnsureSuccessStatusCode();
        var me = (await world.Developer.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me"))!;
        var developer = (await world.Admin.GetFromJsonAsync<DeveloperDto>($"/api/developers/{me.DeveloperId}"))!;
        (await world.Admin.PostAsync($"/api/projects/{extra.ProjectId}/developers/{developer.DeveloperId}", null)).EnsureSuccessStatusCode();

        var assigned = await world.Admin.GetFromJsonAsync<AuditPageDto>($"/api/audit?type=Assignment&search={Uri.EscapeDataString(developer.FullName)}");
        Assert.Contains(assigned!.Entries, entry => entry.Target.Contains(developer.FullName) && entry.Target.Contains(extra.Name));

        (await world.Admin.DeleteAsync($"/api/projects/{extra.ProjectId}")).EnsureSuccessStatusCode();
        var deleted = await world.Admin.GetFromJsonAsync<AuditPageDto>($"/api/audit?search={Uri.EscapeDataString(extra.Name)}");
        Assert.Contains(deleted!.Entries, entry => entry.Action == AuditEntry.Deleted && entry.EntityType == "Project");
        Assert.Contains(deleted.Entries, entry => entry.Action == AuditEntry.Deleted && entry.EntityType == "Assignment");
        var repositories = await world.Admin.GetFromJsonAsync<AuditPageDto>("/api/audit?type=Repository&search=docs");
        Assert.Contains(repositories!.Entries, entry => entry.Action == AuditEntry.Deleted && entry.Target == "docs");
    }
}
