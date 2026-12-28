using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Tests.Integration;

[Collection(ApiCollection.Name)]
public class TemplateTests : IntegrationTest
{
    public TemplateTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task A_template_saved_from_a_project_fills_a_new_project()
    {
        var world = await ArrangeAsync();
        var template = await CreateAsync(world.Admin, new { name = $"Stack {Guid.NewGuid():N}", fromProjectId = world.ProjectId });
        Assert.Equal(2, template.Requirements.Count);

        var response = await world.Admin.PostAsJsonAsync("/api/projects",
            new { name = $"Copy {Guid.NewGuid():N}", templateId = template.SetupTemplateId });
        response.EnsureSuccessStatusCode();
        var project = (await response.Content.ReadFromJsonAsync<ProjectDetailDto>())!;

        Assert.Contains(project.Requirements, item => item.SoftwareKey == SoftwareCatalog.NodeJs && item.RequiredVersion == "20.x");
        Assert.Equal(2, project.Requirements.Count);
    }

    [Fact]
    public async Task Applying_a_template_keeps_existing_requirements()
    {
        var world = await ArrangeAsync();
        var template = await CreateAsync(world.Admin, new
        {
            name = $"Java {Guid.NewGuid():N}",
            requirements = new object[]
            {
                new { softwareKey = SoftwareCatalog.NodeJs, versionRule = "Latest" },
                new { softwareKey = SoftwareCatalog.Java, requiredVersion = "21", versionRule = "Minimum" }
            }
        });

        var response = await world.Admin.PostAsync($"/api/projects/{world.ProjectId}/templates/{template.SetupTemplateId}", null);
        var result = (await response.Content.ReadFromJsonAsync<ApplyTemplateResult>())!;

        Assert.Equal(1, result.Added);
        Assert.Equal(new[] { "Node.js" }, result.Skipped);
        var requirements = (await DetailAsync(world)).Requirements;
        Assert.Equal("20.x", requirements.Single(item => item.SoftwareKey == SoftwareCatalog.NodeJs).RequiredVersion);
        Assert.Contains(requirements, item => item.SoftwareKey == SoftwareCatalog.Java);
    }

    [Fact]
    public async Task Templates_can_be_edited_and_deleted()
    {
        var world = await ArrangeAsync();
        var template = await CreateAsync(world.Admin, new { name = $"Edit {Guid.NewGuid():N}", fromProjectId = world.ProjectId });

        var response = await world.Admin.PutAsJsonAsync($"/api/templates/{template.SetupTemplateId}", new
        {
            template.Name,
            template.Revision,
            requirements = new object[]
            {
                new { softwareKey = SoftwareCatalog.Git, requiredVersion = "2.40", versionRule = "Minimum" },
                new { category = "Setting", softwareKey = "git.longpaths" }
            }
        });
        response.EnsureSuccessStatusCode();
        var updated = (await response.Content.ReadFromJsonAsync<SetupTemplateDto>())!;
        Assert.Equal(2, updated.Requirements.Count);
        Assert.Equal("2.40", updated.Requirements.Single(item => item.SoftwareKey == SoftwareCatalog.Git).RequiredVersion);

        (await world.Admin.DeleteAsync($"/api/templates/{template.SetupTemplateId}")).EnsureSuccessStatusCode();
        var remaining = await world.Admin.GetFromJsonAsync<List<SetupTemplateDto>>("/api/templates");
        Assert.DoesNotContain(remaining!, item => item.SetupTemplateId == template.SetupTemplateId);
    }

    [Fact]
    public async Task Invalid_templates_and_developer_access_are_refused()
    {
        var world = await ArrangeAsync();
        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/templates", new { name = "Empty" }),
            HttpStatusCode.BadRequest, "requirements");
        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/templates",
            new { name = "Bad", requirements = new[] { new { softwareKey = "malware", versionRule = "Latest" } } }),
            HttpStatusCode.BadRequest, "requirements");
        await AssertFieldError(await world.Admin.PostAsJsonAsync("/api/projects", new { name = $"Missing {Guid.NewGuid():N}", templateId = -1 }),
            HttpStatusCode.BadRequest, "templateId");
        Assert.Equal(HttpStatusCode.Forbidden, (await world.Developer.GetAsync("/api/templates")).StatusCode);
    }

    private static async Task<SetupTemplateDto> CreateAsync(HttpClient admin, object body)
    {
        var response = await admin.PostAsJsonAsync("/api/templates", body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SetupTemplateDto>())!;
    }
}
