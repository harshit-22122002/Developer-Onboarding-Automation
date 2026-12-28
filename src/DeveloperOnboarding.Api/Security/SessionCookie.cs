using System.Security.Claims;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Security;

/// <summary>
/// The dashboard keeps its session in an HttpOnly cookie. The cookie is only honoured together with a custom
/// header, which other sites cannot send without passing CORS. API clients keep using bearer tokens.
/// </summary>
public static class SessionCookie
{
    public const string Name = "doa.session";
    public const string Header = "X-Dashboard-Session";

    public static bool IsRequested(HttpRequest request) => request.Headers[Header] == "1";

    public static string? Read(HttpRequest request) =>
        IsRequested(request) && !request.Headers.ContainsKey("Authorization") ? request.Cookies[Name] : null;

    public static AuthResponse Issue(HttpContext context, AuthResponse session)
    {
        if (!IsRequested(context.Request) || string.IsNullOrEmpty(session.Token))
        {
            return session;
        }

        var options = CreateOptions(context);
        options.MaxAge = JwtTokenService.Lifetime;
        context.Response.Cookies.Append(Name, session.Token, options);
        return session with { Token = string.Empty };
    }

    public static void Clear(HttpContext context)
    {
        if (IsRequested(context.Request))
        {
            context.Response.Cookies.Delete(Name, CreateOptions(context));
        }
    }

    private static CookieOptions CreateOptions(HttpContext context) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = context.Request.IsHttps || !context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment(),
        Path = "/api",
        IsEssential = true
    };
}

public class SessionService
{
    private readonly AppDbContext _db;

    public SessionService(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Returns the account behind a valid session, or null when the session has ended.</summary>
    public async Task<User?> FindActiveUserAsync(ClaimsPrincipal? principal)
    {
        // Tokens issued before session versions existed count as version 0.
        var claim = principal?.FindFirstValue(JwtTokenService.SessionVersionClaim) ?? "0";
        if (!int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !int.TryParse(claim, out var sessionVersion))
        {
            return null;
        }

        var sessionId = principal!.FindFirstValue(JwtTokenService.SessionIdClaim);
        return await _db.Users.AsNoTracking().FirstOrDefaultAsync(user => user.UserId == userId && user.IsActive
            && user.SessionVersion == sessionVersion
            && (sessionId == null || !_db.RevokedSessions.Any(revoked => revoked.SessionId == sessionId)));
    }

    public async Task RevokeAsync(ClaimsPrincipal principal)
    {
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return;
        }

        var sessionId = principal.FindFirstValue(JwtTokenService.SessionIdClaim);
        if (sessionId is null)
        {
            // Tokens from before session ids can only be ended together with the account's other sessions.
            await _db.Users.Where(user => user.UserId == userId)
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.SessionVersion, user => user.SessionVersion + 1));
            return;
        }

        var now = DateTime.UtcNow;
        await _db.RevokedSessions.Where(revoked => revoked.ExpiresAt < now).ExecuteDeleteAsync();
        if (await _db.RevokedSessions.AnyAsync(revoked => revoked.SessionId == sessionId))
        {
            return;
        }

        _db.RevokedSessions.Add(new RevokedSession { SessionId = sessionId, ExpiresAt = now + JwtTokenService.Lifetime + TimeSpan.FromMinutes(5) });
        await _db.SaveChangesAsync();
    }
}

/// <summary>Holds an account with a temporary password on the password change until it is replaced.</summary>
public static class PasswordChangeGate
{
    public const string RequiredItem = "MustChangePassword";

    public static IApplicationBuilder UsePasswordChangeGate(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var path = context.Request.Path;
        if (context.Items.ContainsKey(RequiredItem) && path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/auth"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Change your temporary password to continue." });
            return;
        }

        await next(context);
    });
}
