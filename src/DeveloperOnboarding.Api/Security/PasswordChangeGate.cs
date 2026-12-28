namespace DeveloperOnboarding.Api.Security;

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
