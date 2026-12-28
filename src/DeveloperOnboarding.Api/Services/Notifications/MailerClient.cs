using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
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

/// <summary>Hands emails to the Nodemailer service. In Development it starts that service itself.</summary>
public sealed class MailerClient : IEmailSender, IDisposable
{
    private readonly IHttpClientFactory _clients;
    private readonly EmailOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<MailerClient> _logger;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private Process? _process;
    private Uri? _localUrl;
    private string _localToken = string.Empty;
    private DateTime _nextStart = DateTime.MinValue;
    private bool _warned;

    public MailerClient(IHttpClientFactory clients, IOptions<EmailOptions> options, IHostEnvironment environment, ILogger<MailerClient> logger)
    {
        _clients = clients;
        _options = options.Value;
        _environment = environment;
        _logger = logger;
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        if (_options.MailerUrl.Length > 0)
        {
            if (_options.MailerToken.Length >= 32 && Uri.TryCreate(_options.MailerUrl, UriKind.Absolute, out var url)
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

        await _startLock.WaitAsync(cancellationToken);
        try
        {
            if (_process is { HasExited: false } && _localUrl is not null)
            {
                return true;
            }

            if (DateTime.UtcNow < _nextStart)
            {
                return false;
            }

            _nextStart = DateTime.UtcNow.AddSeconds(30);
            return await StartLocalAsync(cancellationToken);
        }
        finally
        {
            _startLock.Release();
        }
    }

    private async Task<bool> StartLocalAsync(CancellationToken cancellationToken)
    {
        StopLocal();
        var folder = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "..", "mailer"));
        if (!File.Exists(Path.Combine(folder, "server.mjs")) || !Directory.Exists(Path.Combine(folder, "node_modules", "nodemailer")))
        {
            WarnOnce("The Nodemailer service is not installed. Run \"npm install\" in the mailer folder. Emails stay queued.");
            return false;
        }

        _localToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("server.mjs");
        start.Environment["MAILER_TOKEN"] = _localToken;
        start.Environment["MAILER_HOST"] = "127.0.0.1";
        start.Environment["MAILER_PORT"] = "0";
        start.Environment["MAILER_PARENT"] = "true";
        // Preview is only a fallback: SMTP settings in mailer/.env still take precedence.
        start.Environment["MAILER_PREVIEW"] = "true";

        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, line) =>
        {
            if (line.Data is null)
            {
                return;
            }

            var parts = line.Data.Split(' ');
            if (parts is ["MAILER_READY", var port, var mode] && int.TryParse(port, out var number))
            {
                _logger.LogInformation("Nodemailer service started in {Mode} mode", mode);
                ready.TrySetResult(number);
            }
            else
            {
                _logger.LogInformation("Mailer: {Line}", line.Data);
            }
        };
        process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is { Length: > 0 } && line.Data.StartsWith("Error", StringComparison.Ordinal))
            {
                _logger.LogWarning("Mailer: {Line}", line.Data);
            }
        };
        process.Exited += (_, _) => ready.TrySetCanceled();

        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            process.Dispose();
            WarnOnce("Node.js was not found, so the Nodemailer service cannot start. Emails stay queued.");
            return false;
        }

        _process = process;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            var port = await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            _localUrl = new Uri($"http://127.0.0.1:{port}/");
            return true;
        }
        catch (Exception exception) when (exception is TimeoutException || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning("The Nodemailer service did not start. Emails stay queued.");
            StopLocal();
            return false;
        }
    }

    public async Task<DeliveryResult> SendAsync(EmailNotification email, CancellationToken cancellationToken)
    {
        var configured = _options.MailerUrl.Length > 0;
        var baseUrl = configured ? new Uri(_options.MailerUrl.TrimEnd('/') + "/") : _localUrl;
        if (baseUrl is null)
        {
            return new DeliveryResult(false, Error: "The mailer is not running.");
        }

        var content = JsonSerializer.Deserialize<EmailContent>(email.Content, NotificationService.Json)!;
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl, "send"))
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
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configured ? _options.MailerToken : _localToken);

        try
        {
            using var response = await _clients.CreateClient(nameof(MailerClient)).SendAsync(request, cancellationToken);
            MailerReply? reply = null;
            try
            {
                reply = await response.Content.ReadFromJsonAsync<MailerReply>(NotificationService.Json, cancellationToken);
            }
            catch (JsonException exception)
            {
                // A non-JSON reply is expected from a proxy or a crashed process; the status code is used instead.
                _logger.LogDebug(exception, "Mailer reply was not JSON");
            }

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
        catch (Exception exception) when (exception is HttpRequestException || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new DeliveryResult(false, Error: "The mailer could not be reached.");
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

    private void StopLocal()
    {
        _localUrl = null;
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.Close();
                if (!_process.WaitForExit(3000))
                {
                    _process.Kill(true);
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
        }

        _process.Dispose();
        _process = null;
    }

    public void Dispose() => StopLocal();

    private record MailerReply(string? Mode, string? Message, bool? Retryable);
}
