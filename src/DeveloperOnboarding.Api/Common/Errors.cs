using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Common;

/// <summary>Expected business errors. The message is safe to show to the caller.</summary>
public class AppException : Exception
{
    public AppException(int statusCode, string message, string? field = null) : base(message)
    {
        StatusCode = statusCode;
        Field = field;
    }

    public int StatusCode { get; }

    /// <summary>The request field the error belongs to, so the form can show it beside that field.</summary>
    public string? Field { get; }

    public static AppException Invalid(string field, string message) => new(StatusCodes.Status400BadRequest, message, field);
    public static AppException Taken(string field, string message) => new(StatusCodes.Status409Conflict, message, field);
    public static AppException TooManyRequests(string message) => new(StatusCodes.Status429TooManyRequests, message);

    public static AppException BadRequest(string message) => new(StatusCodes.Status400BadRequest, message);
    public static AppException Unauthorized(string message) => new(StatusCodes.Status401Unauthorized, message);
    public static AppException Forbidden(string message) => new(StatusCodes.Status403Forbidden, message);
    public static AppException NotFound(string message) => new(StatusCodes.Status404NotFound, message);
    public static AppException Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, message) = exception switch
        {
            AppException app => (app.StatusCode, app.Message),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Someone else changed this at the same time. Reload and try again."),
            DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 or 547 } } =>
                (StatusCodes.Status409Conflict, "The change conflicts with existing data."),
            BadHttpRequestException bad => (bad.StatusCode, bad.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? "The request is too large."
                : "The request could not be read."),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred. Try again.")
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(exception, "Unhandled error for {Method} {Path} ({TraceId})", context.Request.Method, context.Request.Path, context.TraceIdentifier);
        }
        else if (exception is DbUpdateException and not DbUpdateConcurrencyException)
        {
            _logger.LogWarning(exception, "Database rejected {Method} {Path} ({TraceId})", context.Request.Method, context.Request.Path, context.TraceIdentifier);
        }
        else
        {
            _logger.LogWarning("{Method} {Path} rejected with {Status}: {Message}", context.Request.Method, context.Request.Path, status, message);
        }

        context.Response.StatusCode = status;
        var errors = exception is AppException { Field: { } field }
            ? new Dictionary<string, string[]> { [field] = new[] { message } }
            : null;
        await context.Response.WriteAsJsonAsync(new { message, errors, traceId = context.TraceIdentifier }, cancellationToken);
        return true;
    }
}

/// <summary>Writes one line per API request. Bodies and headers are never logged.</summary>
public class RequestLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestLoggingMiddleware> _logger;

    public RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        await _next(context);
        _logger.LogInformation("HTTP {Method} {Path} responded {Status} in {Elapsed} ms",
            context.Request.Method, context.Request.Path, context.Response.StatusCode, started.ElapsedMilliseconds);
    }
}
