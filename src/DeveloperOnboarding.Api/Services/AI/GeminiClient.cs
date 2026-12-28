using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services.AI;

public class GeminiOptions
{
    /// <summary>Set with user secrets or the Gemini__ApiKey environment variable. Never commit it.</summary>
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "gemini-3.5-flash-lite";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/";
    /// <summary>Total time for one request, including retries.</summary>
    public int TimeoutSeconds { get; set; } = 30;
    public int FailuresBeforePause { get; set; } = 3;
    public int PauseSeconds { get; set; } = 120;
}

/// <summary>Stops calling Gemini for a while after repeated failures, so users get rule-based answers at once.</summary>
public class GeminiCircuitBreaker
{
    private readonly object _gate = new();
    private int _failures;
    private DateTime _pausedUntil = DateTime.MinValue;

    public bool IsPaused
    {
        get
        {
            lock (_gate)
            {
                return DateTime.UtcNow < _pausedUntil;
            }
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _failures = 0;
            _pausedUntil = DateTime.MinValue;
        }
    }

    public bool RecordFailure(int limit, TimeSpan pause)
    {
        lock (_gate)
        {
            if (++_failures < Math.Max(1, limit))
            {
                return false;
            }

            _pausedUntil = DateTime.UtcNow + pause;
            // After the pause a single failure pauses again.
            _failures = Math.Max(0, limit - 1);
            return true;
        }
    }
}

public interface IGenerativeClient
{
    bool IsConfigured { get; }
    string Model { get; }

    /// <summary>Returns the model's JSON text, or null when the call fails.</summary>
    Task<string?> GenerateJsonAsync(string operation, string prompt, CancellationToken cancellationToken = default);
}

public class GeminiClient : IGenerativeClient
{
    private const int MaxAttempts = 3;

    private readonly HttpClient _http;
    private readonly GeminiOptions _options;
    private readonly ILogger<GeminiClient> _logger;
    private readonly GeminiCircuitBreaker _breaker;

    public GeminiClient(HttpClient http, IOptions<GeminiOptions> options, ILogger<GeminiClient> logger, GeminiCircuitBreaker? breaker = null)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
        _breaker = breaker ?? new GeminiCircuitBreaker();
        _http.BaseAddress = new Uri(_options.BaseUrl);
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey);

    public string Model => _options.Model;

    public async Task<string?> GenerateJsonAsync(string operation, string prompt, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured || _breaker.IsPaused)
        {
            return null;
        }

        var answer = await TryGenerateAsync(operation, prompt, cancellationToken);
        if (answer is not null)
        {
            _breaker.RecordSuccess();
        }
        else if (_breaker.RecordFailure(_options.FailuresBeforePause, TimeSpan.FromSeconds(_options.PauseSeconds)))
        {
            _logger.LogWarning("Gemini paused for {Seconds} seconds after repeated failures", _options.PauseSeconds);
        }

        return answer;
    }

    private async Task<string?> TryGenerateAsync(string operation, string prompt, CancellationToken outer)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(outer);
        limit.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));
        var cancellationToken = limit.Token;
        var timer = Stopwatch.StartNew();
        try
        {
            using var response = await SendWithRetryAsync(operation, prompt, timer, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return document.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")
                .EnumerateArray()
                .Select(part => part.TryGetProperty("text", out var text) ? text.GetString() : null)
                .LastOrDefault(text => !string.IsNullOrWhiteSpace(text));
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            _logger.LogWarning(exception, "Gemini {Operation} failed after {Elapsed} ms", operation, timer.ElapsedMilliseconds);
            return null;
        }
    }

    /// <summary>Gemini refuses requests for short periods when a model is busy, so those are tried again.</summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(string operation, string prompt, Stopwatch timer,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"models/{Uri.EscapeDataString(_options.Model)}:generateContent")
            {
                Content = JsonContent.Create(new
                {
                    contents = new[] { new { role = "user", parts = new[] { new { text = prompt } } } },
                    generationConfig = new { responseMimeType = "application/json" }
                })
            };
            request.Headers.Add("x-goog-api-key", _options.ApiKey);

            var response = await _http.SendAsync(request, cancellationToken);
            _logger.LogInformation("Gemini {Operation} model={Model} attempt={Attempt} status={Status} promptChars={PromptChars} ms={Elapsed}",
                operation, _options.Model, attempt, (int)response.StatusCode, prompt.Length, timer.ElapsedMilliseconds);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            // Google's error text says whether this is the key, the quota or an overloaded model.
            _logger.LogWarning("Gemini {Operation} was refused: {Reason}", operation,
                LogRedactor.Redact(await response.Content.ReadAsStringAsync(cancellationToken), 1000));
            var temporary = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
                or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout;
            if (!temporary || attempt == MaxAttempts)
            {
                return response;
            }

            response.Dispose();
            await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken);
        }
    }
}
