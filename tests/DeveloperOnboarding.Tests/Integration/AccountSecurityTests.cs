using System.Net;
using System.Net.Http.Json;

namespace DeveloperOnboarding.Tests.Integration;

public class AccountSecurityTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public AccountSecurityTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("someone@gmail.com")]
    [InlineData("someone@company.local.evil.com")]
    public async Task Registration_is_limited_to_the_company_domain(string email)
    {
        var response = await RegisterAsync(email, ApiFactory.Password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Company_addresses_can_register_with_a_strong_password()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync("weak@company.local", "aaaaaaaa")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync("new.joiner@company.local", ApiFactory.Password)).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_requires_the_current_one_and_replaces_it()
    {
        const string email = "rotate@company.local";
        const string replacement = "Rotated#Pass2026";
        (await RegisterAsync(email, ApiFactory.Password)).EnsureSuccessStatusCode();
        var client = await _factory.SignInAsync(email);

        Task<HttpResponseMessage> Change(string current, string next) =>
            client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = current, newPassword = next });

        Assert.Equal(HttpStatusCode.BadRequest, (await Change("Wrong#Pass2026", replacement)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Change(ApiFactory.Password, "password")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Change(ApiFactory.Password, replacement)).StatusCode);

        var oldLogin = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = ApiFactory.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        await _factory.SignInAsync(email, replacement);
    }

    [Fact]
    public async Task Health_checks_the_database_and_responses_carry_security_headers()
    {
        var client = _factory.CreateClient();

        var health = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("nosniff", health.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", health.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/does-not-exist")).StatusCode);
    }

    private Task<HttpResponseMessage> RegisterAsync(string email, string password) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new { email, password });
}
