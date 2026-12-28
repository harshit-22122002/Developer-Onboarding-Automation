using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperOnboarding.Tests.Integration;

public class StrictApiFactory : ApiFactory
{
    protected override bool EnforcesAccountRules => true;
}

public class AccountLinkTests : IClassFixture<StrictApiFactory>
{
    private const string NewPassword = "Chosen#Pass2026";
    private readonly StrictApiFactory _factory;

    public AccountLinkTests(StrictApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task A_registered_developer_verifies_their_email_before_signing_in()
    {
        var email = NewEmail();
        var client = _factory.CreateClient();
        var registered = await (await client.PostAsJsonAsync("/api/auth/register", new { email, password = ApiFactory.Password }))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.True(registered!.VerificationRequired);
        Assert.Empty(registered.Token);

        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(email, ApiFactory.Password)).StatusCode);

        var token = await LinkTokenAsync(email, EmailKinds.EmailVerification);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/verify-email", new { token })).StatusCode);
        await _factory.SignInAsync(email);
    }

    [Fact]
    public async Task A_password_reset_link_works_once_and_ends_other_sessions()
    {
        var email = NewEmail();
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        (await admin.PostAsJsonAsync("/api/developers", ApiFactory.NewDeveloper(email))).EnsureSuccessStatusCode();
        var developer = await _factory.SignInAsync(email);
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "nobody@company.local" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email })).StatusCode);
        var token = await LinkTokenAsync(email, EmailKinds.PasswordResetLink);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = NewPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = NewPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await developer.GetAsync("/api/auth/me")).StatusCode);
        var fresh = await _factory.SignInAsync(email, NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/api/dashboard/developer")).StatusCode);
    }

    [Fact]
    public async Task An_invited_developer_chooses_their_own_password()
    {
        var email = NewEmail();
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        var project = await (await admin.PostAsJsonAsync("/api/projects", new { name = "Invitation Project" }))
            .Content.ReadFromJsonAsync<ProjectDetailDto>();
        var response = await admin.PostAsJsonAsync("/api/developers",
            ApiFactory.NewDeveloper(email, ("password", null), ("sendInvitation", true), ("projectIds", new[] { project!.ProjectId })));
        response.EnsureSuccessStatusCode();
        var created = (await response.Content.ReadFromJsonAsync<DeveloperDto>())!;
        Assert.Equal(AccountStates.Invited, created.AccountState);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await admin.PostAsync($"/api/developers/{created.DeveloperId}/invitation", null)).StatusCode);

        var invitation = await InvitationAsync(email);
        Assert.Contains(invitation.Details, detail => detail.Label == "Projects" && detail.Value == "Invitation Project");
        var token = await LinkTokenAsync(email, EmailKinds.Invitation);
        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/reset-password", new { token, newPassword = NewPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/accept-invitation", new { token, newPassword = NewPassword })).StatusCode);

        var developer = await _factory.SignInAsync(email, NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await developer.GetAsync("/api/dashboard/developer")).StatusCode);
    }

    [Fact]
    public async Task A_temporary_password_must_be_replaced_first()
    {
        var email = NewEmail();
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        (await admin.PostAsJsonAsync("/api/developers", ApiFactory.NewDeveloper(email))).EnsureSuccessStatusCode();
        var developer = await _factory.SignInAsync(email);

        Assert.True((await developer.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me"))!.MustChangePassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.GetAsync("/api/dashboard/developer")).StatusCode);

        (await developer.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = ApiFactory.Password, newPassword = NewPassword }))
            .EnsureSuccessStatusCode();
        var fresh = await _factory.SignInAsync(email, NewPassword);
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/api/dashboard/developer")).StatusCode);
    }

    [Fact]
    public async Task Account_links_stay_out_of_the_email_log_and_are_removed_after_delivery()
    {
        var email = NewEmail();
        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", new { email, password = ApiFactory.Password })).EnsureSuccessStatusCode();
        var token = await LinkTokenAsync(email, EmailKinds.EmailVerification);
        var admin = await _factory.SignInAsync(ApiFactory.AdminEmail);
        Assert.DoesNotContain(token, await admin.GetStringAsync("/api/emails"));

        using var scope = _factory.Services.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<EmailDispatcher>();
        while (await dispatcher.DispatchAsync() > 0)
        {
        }

        Assert.Contains(_factory.Mail.Delivered, item => item.Recipient == email && item.Content.Contains(token));
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailNotifications
            .SingleAsync(item => item.Recipient == email && item.Kind == EmailKinds.EmailVerification);
        Assert.Null(stored.ProtectedLink);
        Assert.DoesNotContain(token, stored.Content);
    }

    [Fact]
    public async Task The_dashboard_session_lives_in_a_cookie_that_sign_out_revokes()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(SessionCookie.Header, "1");
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = ApiFactory.AdminEmail, password = ApiFactory.Password });
        Assert.Empty((await login.Content.ReadFromJsonAsync<AuthResponse>())!.Token);
        var cookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);

        var pair = cookie.Split(';')[0];
        var forged = _factory.CreateClient();
        forged.DefaultRequestHeaders.Add("Cookie", pair);
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/auth/me")).StatusCode);

        (await client.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        forged.DefaultRequestHeaders.Add(SessionCookie.Header, "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_only_that_session()
    {
        var first = await _factory.SignInAsync(ApiFactory.AdminEmail);
        var second = await _factory.SignInAsync(ApiFactory.AdminEmail);
        (await first.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/api/auth/me")).StatusCode);
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@company.local";

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password });

    private async Task<EmailContent> InvitationAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var message = await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailNotifications.AsNoTracking()
            .Where(item => item.Recipient == email && item.Kind == EmailKinds.Invitation)
            .OrderByDescending(item => item.EmailNotificationId).FirstAsync();
        return JsonSerializer.Deserialize<EmailContent>(message.Content, NotificationService.Json)!;
    }

    private async Task<string> LinkTokenAsync(string email, string kind)
    {
        using var scope = _factory.Services.CreateScope();
        var message = await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailNotifications.AsNoTracking()
            .Where(item => item.Recipient == email && item.Kind == kind).OrderByDescending(item => item.EmailNotificationId).FirstAsync();
        Assert.True(scope.ServiceProvider.GetRequiredService<SecretLinks>().Reveal(message));
        var url = JsonSerializer.Deserialize<EmailContent>(message.Content, NotificationService.Json)!.Action!.Url;
        return url[(url.IndexOf("#token=", StringComparison.Ordinal) + 7)..];
    }
}
