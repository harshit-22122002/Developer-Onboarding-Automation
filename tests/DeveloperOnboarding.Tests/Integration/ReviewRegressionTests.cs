using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DeveloperOnboarding.Tests.Integration;

public class ReviewRegressionTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public ReviewRegressionTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Self_registration_generates_the_employee_code()
    {
        const string email = "generated-code@company.local";
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register",
            new { email, password = ApiFactory.Password, employeeCode = "DEV-0005" });
        response.EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var developer = await db.Developers.Include(item => item.User).SingleAsync(item => item.User.Email == email);
        Assert.Matches("^DEV-[0-9A-F]{8}$", developer.EmployeeCode);
    }

    [Fact]
    public async Task Admin_creates_a_developer_with_projects_and_duplicate_codes_are_refused()
    {
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        var projectResponse = await admin.PostAsJsonAsync("/api/projects", new { name = "Review project" });
        projectResponse.EnsureSuccessStatusCode();
        var project = (await projectResponse.Content.ReadFromJsonAsync<ProjectDetailDto>())!;

        var created = await admin.PostAsJsonAsync("/api/developers", new
        {
            email = "assigned-review@company.local",
            password = ApiFactory.Password,
            employeeCode = "REVIEW-1",
            projectIds = new[] { project.ProjectId }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var developer = (await created.Content.ReadFromJsonAsync<DeveloperDto>())!;
        Assert.Equal(project.ProjectId, Assert.Single(developer.Projects).ProjectId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var role = await db.Roles.SingleAsync(item => item.RoleName == RoleNames.Developer);
        db.Users.Add(new User
        {
            Email = "duplicate-code@company.local",
            RoleId = role.RoleId,
            Developer = new Developer { EmployeeCode = "REVIEW-1" }
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        using var check = _factory.Services.CreateScope();
        var fresh = check.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await fresh.Users.AnyAsync(item => item.Email == "duplicate-code@company.local"));
    }

    [Theory]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [InlineData("Development", true)]
    public async Task Demo_data_is_seeded_only_in_development(string environmentName, bool expectDemo)
    {
        var connection = $@"Server=(localdb)\MSSQLLocalDB;Database=DOA_Tests_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection).Options;
        await using var db = new AppDbContext(options);
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Seed:DemoData"] = "true"
            }).Build();

            await DbSeeder.SeedAsync(db, configuration, new TestEnvironment { EnvironmentName = environmentName });

            Assert.Equal(expectDemo, await db.Users.AnyAsync(item => item.Email == "dev2041@company.local"));
            Assert.Equal(expectDemo, await db.Projects.AnyAsync());
            Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Production_refuses_to_seed_the_demo_admin()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:AdminEmail"] = "admin@company.local",
            ["Seed:AdminPassword"] = ApiFactory.Password
        }).Build();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DbSeeder.SeedAsync(db, configuration, new TestEnvironment { EnvironmentName = "Production" }));
        Assert.False(await db.Users.AnyAsync(item => item.Email == "admin@company.local"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("ReplaceThisDevelopmentKeyWithALongerSecretValue123!")]
    [InlineData("LocalDevelopmentOnlyKey-ReplaceOutsideDevelopment-0123456789")]
    public void Api_does_not_start_with_a_missing_or_published_signing_key(string key)
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting("Jwt:Key", key));

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Jwt:Key", error.ToString());
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/register")]
    public async Task Credential_endpoints_limit_repeated_attempts(string path)
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:CredentialPermitsPerMinute", "2"));
        using var client = factory.CreateClient();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var response = await client.PostAsJsonAsync(path, new { email = "nobody@gmail.com", password = "Wrong#Pass2026" });
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        var limited = await client.PostAsJsonAsync(path, new { email = "nobody@gmail.com", password = "Wrong#Pass2026" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = string.Empty;
        public string ApplicationName { get; set; } = "DeveloperOnboarding.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
