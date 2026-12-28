using System.Net.Http.Headers;
using System.Net.Http.Json;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

/// <summary>Hosts the API on a throw-away SQL Server LocalDB database that is dropped afterwards.</summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@test.local";
    public const string Password = "Test#Pass2026";

    private readonly string _connectionString =
        $@"Server=(localdb)\MSSQLLocalDB;Database=DOA_Tests_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True";

    /// <summary>A valid developer request with the given fields replaced.</summary>
    public static Dictionary<string, object?> NewDeveloper(string email, params (string Field, object? Value)[] fields)
    {
        var body = new Dictionary<string, object?>
        {
            ["email"] = email, ["password"] = Password, ["fullName"] = "Test Developer", ["jobTitle"] = "Engineer",
            ["department"] = "Engineering", ["employmentType"] = "Full-time", ["startDate"] = "2026-01-05"
        };
        foreach (var (field, value) in fields)
        {
            body[field] = value;
        }

        return body;
    }

    public FakeGenerativeClient Gemini { get; } = new();
    public FakeEmailSender Mail { get; } = new();

    /// <summary>Most tests sign in straight away with the password an administrator chose.</summary>
    protected virtual bool EnforcesAccountRules => false;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("Jwt:Key", "integration-test-signing-key-0123456789abcdef");
        builder.UseSetting("Jwt:Issuer", "tests");
        builder.UseSetting("Jwt:Audience", "tests");
        builder.UseSetting("Seed:AdminEmail", AdminEmail);
        builder.UseSetting("Seed:AdminPassword", Password);
        builder.UseSetting("Seed:DemoData", "false");
        builder.UseSetting("RateLimiting:CredentialPermitsPerMinute", "10000");
        builder.UseSetting("RateLimiting:AnalysisPermitsPerMinute", "10000");
        builder.UseSetting("Email:Dispatch", "false");
        builder.UseSetting("Monitoring:Enabled", "false");
        builder.UseSetting("AgentInstaller:Path", Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.exe"));
        builder.UseSetting("Accounts:RequireEmailVerification", EnforcesAccountRules.ToString());
        builder.UseSetting("Accounts:RequirePasswordChange", EnforcesAccountRules.ToString());
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IGenerativeClient>(Gemini);
            services.AddSingleton<IEmailSender>(Mail);
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        using (var scope = Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
        }

        await DisposeAsync();
    }

    public async Task<HttpClient> SignInAsync(string email, string password = Password)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        return client;
    }

    public HttpClient DeviceClient(RegisterDeviceResponse device)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(DeviceHeaders.DeviceId, device.DeviceId.ToString());
        client.DefaultRequestHeaders.Add(DeviceHeaders.DeviceKey, device.DeviceKey);
        return client;
    }
}

public class FakeEmailSender : IEmailSender
{
    public List<EmailNotification> Delivered { get; } = new();
    public DeliveryResult Result { get; set; } = new(true);

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<DeliveryResult> SendAsync(EmailNotification email, CancellationToken cancellationToken)
    {
        if (Result.Delivered)
        {
            Delivered.Add(email);
        }

        return Task.FromResult(Result);
    }
}

public class FakeGenerativeClient : IGenerativeClient
{
    public bool IsConfigured => Response is not null;

    public string Model => "fake";

    public string? Response { get; set; }

    /// <summary>Runs once during the next call, to change data while a plan is being built.</summary>
    public Func<Task>? During { get; set; }

    public async Task<string?> GenerateJsonAsync(string operation, string prompt, CancellationToken cancellationToken = default)
    {
        if (During is { } during)
        {
            During = null;
            await during();
        }

        return Response;
    }
}
