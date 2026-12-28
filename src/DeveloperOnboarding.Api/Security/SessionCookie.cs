using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Services;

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
