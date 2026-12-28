using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services.Notifications;

/// <summary>Delivers queued emails and retries temporary failures with growing delays.</summary>
public class EmailDispatcher
{
    private const int BatchSize = 20;
    private const int FirstRetryDelaySeconds = 15;
    private const int BackoffFactor = 4;
    private const int MaxRetryDelaySeconds = 3600;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private readonly AppDbContext _db;
    private readonly IEmailSender _sender;
    private readonly EmailOptions _options;
    private readonly SecretLinks _links;
    private readonly ILogger<EmailDispatcher> _logger;

    public EmailDispatcher(AppDbContext db, IEmailSender sender, IOptions<EmailOptions> options, SecretLinks links,
        ILogger<EmailDispatcher> logger)
    {
        _db = db;
        _sender = sender;
        _options = options.Value;
        _links = links;
        _logger = logger;
    }

    public async Task<int> DispatchAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var due = await _db.EmailNotifications.AsNoTracking()
            .Where(item => item.Status == EmailNotification.Pending && item.NextAttemptAt <= now)
            .OrderBy(item => item.EmailNotificationId)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        if (due.Count == 0 || !await _sender.IsAvailableAsync(cancellationToken))
        {
            return 0;
        }

        var handled = 0;
        foreach (var email in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = _db.EmailNotifications.Where(item => item.EmailNotificationId == email.EmailNotificationId);
            var leaseEnd = DateTime.UtcNow + Lease;
            // Claiming the row keeps a second API instance from sending the same email.
            var claimed = await row.Where(item => item.Status == EmailNotification.Pending && item.Attempts == email.Attempts && item.NextAttemptAt <= now)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.Attempts, email.Attempts + 1)
                    .SetProperty(item => item.NextAttemptAt, leaseEnd), cancellationToken);
            if (claimed == 0)
            {
                continue;
            }

            var result = _links.Reveal(email)
                ? await _sender.SendAsync(email, cancellationToken)
                : new DeliveryResult(false, Retryable: false, Error: "The account link could not be read. Request a new one.");
            var attempts = result.Configuration ? email.Attempts : email.Attempts + 1;
            var status = result.Delivered
                ? result.Preview ? EmailNotification.Previewed : EmailNotification.Sent
                : result.Configuration || (result.Retryable && attempts < Math.Max(1, _options.MaxAttempts))
                    ? EmailNotification.Pending
                    : EmailNotification.Failed;
            var error = result.Delivered ? null : Shorten(result.Error ?? "Delivery failed.");
            DateTime? sentAt = result.Delivered ? DateTime.UtcNow : null;
            var next = DateTime.UtcNow + (result.Configuration ? Lease : Backoff(attempts));
            var keptLink = result.Delivered ? null : email.ProtectedLink;
            await row.ExecuteUpdateAsync(update => update
                .SetProperty(item => item.ProtectedLink, keptLink)
                .SetProperty(item => item.Status, status)
                .SetProperty(item => item.Attempts, attempts)
                .SetProperty(item => item.LastError, error)
                .SetProperty(item => item.SentAt, sentAt)
                .SetProperty(item => item.NextAttemptAt, next), CancellationToken.None);
            if (!result.Delivered)
            {
                _logger.LogWarning("Email {EmailId} ({Kind}) attempt {Attempt} failed: {Error}", email.EmailNotificationId, email.Kind, attempts, error);
            }

            handled++;
        }

        return handled;
    }

    public Task<int> RemoveOldAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, _options.RetentionDays));
        return _db.EmailNotifications.Where(item => item.Status != EmailNotification.Pending && item.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    private static TimeSpan Backoff(int attempts) =>
        TimeSpan.FromSeconds(Math.Min(MaxRetryDelaySeconds, FirstRetryDelaySeconds * Math.Pow(BackoffFactor, attempts - 1)));

    private static string Shorten(string value) => value.Length <= 400 ? value : value[..400];
}

public class EmailDispatchWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly EmailOptions _options;
    private readonly ILogger<EmailDispatchWorker> _logger;

    public EmailDispatchWorker(IServiceScopeFactory scopes, IOptions<EmailOptions> options, ILogger<EmailDispatchWorker> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || !_options.Dispatch)
        {
            return;
        }

        await Task.Yield();
        var nextCleanup = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<EmailDispatcher>();
                await dispatcher.DispatchAsync(stoppingToken);
                if (DateTime.UtcNow >= nextCleanup)
                {
                    await dispatcher.RemoveOldAsync(stoppingToken);
                    nextCleanup = DateTime.UtcNow.AddHours(6);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Email dispatch failed");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.PollSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
