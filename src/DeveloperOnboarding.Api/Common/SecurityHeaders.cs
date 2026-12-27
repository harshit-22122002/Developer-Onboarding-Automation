namespace DeveloperOnboarding.Api.Common;

public static class SecurityHeaders
{
    public static void UseSecurityHeaders(this WebApplication app)
    {
        // Swagger UI needs inline scripts and only exists in Development.
        var restrictContent = !app.Environment.IsDevelopment();

        app.Use((context, next) =>
        {
            // Applied when the response starts, so they survive the exception handler clearing the response.
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                if (restrictContent)
                {
                    headers["Content-Security-Policy"] =
                        "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
                }

                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    headers["Cache-Control"] = "no-store";
                }

                return Task.CompletedTask;
            });
            return next(context);
        });
    }
}
