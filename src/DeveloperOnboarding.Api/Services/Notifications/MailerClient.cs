using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DeveloperOnboarding.Api.Entities;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services.Notifications;

public record DeliveryResult(bool Delivered, bool Preview = false, bool Retryable = true, string? Error = null, bool Configuration = false);

public interface IEmailSender
{
    /// <summary>False when no mailer is available, so queued emails wait instead of using up attempts.</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);

    Task<DeliveryResult> SendAsync(EmailNotification email, CancellationToken cancellationToken);
}

/// <summary>Hands emails to the Nodemailer service, using a local one in Development when none is configured.</summary>
public sealed class MailerClient : IEmailSender
{
    private const int MinTokenLength = 32;

    private readonly IHttpClientFactory _clients;
    private readonly EmailOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly LocalMailer _localMailer;
    private readonly ILogger<MailerClient> _logger;
    private bool _warned;

    public MailerClient(IHttpClientFactory clients, IOptions<EmailOptions> options, IHostEnvironment environment, LocalMailer localMailer,
        ILogger<MailerClient> logger)
    {
        _clients = clients;
        _options = options.Value;
        _environment = environment;
        _localMailer = localMailer;
        _logger = logger;
    }

    private bool IsConfigured => _options.MailerUrl.Length > 0;

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (IsConfigured)
        {
            if (_options.MailerToken.Length >= MinTokenLength && Uri.TryCreate(_options.MailerUrl, UriKind.Absolute, out var url)
                && IsAllowedMailerUrl(url))
            {
                return await ProbeAsync(url, _options.MailerToken, cancellationToken);
            }

            WarnOnce("Email:MailerUrl must be https, or http on loopback, and Email:MailerToken at least 32 characters. Emails stay queued.");
            return false;
        }

        if (!_environment.IsDevelopment())
        {
            WarnOnce("Email delivery is not configured. Set Email:MailerUrl and Email:MailerToken. Emails stay queued.");
            return false;
        }

        return await _localMailer.EnsureRunningAsync(cancellationToken);
    }

    public async Task<DeliveryResult> SendAsync(EmailNotification email, CancellationToken cancellationToken)
    {
        var endpoint = IsConfigured
            ? new MailerEndpoint(new Uri(_options.MailerUrl.TrimEnd('/') + "/"), _options.MailerToken)
            : _localMailer.Endpoint;
        if (endpoint is null)
        {
            return new DeliveryResult(false, Error: "The mailer is not running.");
        }

        using var request = CreateRequest(endpoint, email);
        try
        {
            using var response = await _clients.CreateClient(nameof(MailerClient)).SendAsync(request, cancellationToken);
            var reply = await ReadReplyAsync(response, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new DeliveryResult(true, reply?.Mode == "preview");
            }

            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                return new DeliveryResult(false, Configuration: true,
                    Error: reply?.Message ?? $"The mailer answered {(int)response.StatusCode}.");
            }

            return new DeliveryResult(false, Retryable: reply?.Retryable ?? true,
                Error: reply?.Message ?? $"The mailer answered {(int)response.StatusCode}.");
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new DeliveryResult(false, Error: "The mailer could not be reached.");
        }
    }

    private static HttpRequestMessage CreateRequest(MailerEndpoint endpoint, EmailNotification email)
    {
        var content = JsonSerializer.Deserialize<EmailContent>(email.Content, NotificationService.Json)!;
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint.Url, "send"))
        {
            Content = JsonContent.Create(new
            {
                id = email.EmailNotificationId,
                kind = email.Kind,
                to = email.Recipient,
                subject = email.Subject,
                content.Name,
                content.Heading,
                content.Paragraphs,
                content.Details,
                content.Action,
                content.Footer
            }, options: NotificationService.Json)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Token);
        return request;
    }

    private async Task<MailerReply?> ReadReplyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<MailerReply>(NotificationService.Json, cancellationToken);
        }
        catch (JsonException exception)
        {
            _logger.LogDebug(exception, "The mailer reply was not JSON");
            return null;
        }
    }

    /// <summary>HTTP is allowed only on this computer. A remote mailer must use HTTPS.</summary>
    public static bool IsAllowedMailerUrl(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback);

    private async Task<bool> ProbeAsync(Uri url, string token, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url.ToString().TrimEnd('/') + "/health"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _clients.CreateClient(nameof(MailerClient)).SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            WarnOnce($"The mailer health check answered {(int)response.StatusCode}. Emails stay queued.");
            return false;
        }
        catch (Exception exception) when (exception is HttpRequestException || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            WarnOnce("The mailer could not be reached. Emails stay queued.");
            return false;
        }
    }

    private void WarnOnce(string message)
    {
        if (!_warned)
        {
            _warned = true;
            _logger.LogWarning("{Message}", message);
        }
    }

    private record MailerReply(string? Mode, string? Message, bool? Retryable);
}
