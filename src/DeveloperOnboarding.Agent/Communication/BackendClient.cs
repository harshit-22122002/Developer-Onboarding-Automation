using System.Net;
using System.Net.Http.Json;
using DeveloperOnboarding.Agent.Registration;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Communication;

public class BackendException : Exception
{
    public BackendException(HttpStatusCode statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode StatusCode { get; }
}

/// <summary>Backend communication over HTTPS polling. Adds the device credential to each request.</summary>
public class BackendClient
{
    private readonly HttpClient _http;
    private readonly DeviceCredentialStore _store;

    public BackendClient(HttpClient http, DeviceCredentialStore store)
    {
        _http = http;
        _store = store;
    }

    public Task<RegisterDeviceResponse> RegisterAsync(RegisterDeviceRequest request, CancellationToken cancellationToken) =>
        SendAsync<RegisterDeviceResponse>(HttpMethod.Post, "api/agent/register", request, authenticate: false, cancellationToken)!;

    public Task<HeartbeatResponse> HeartbeatAsync(CancellationToken cancellationToken) =>
        SendAsync<HeartbeatResponse>(HttpMethod.Post, "api/agent/heartbeat",
            new HeartbeatRequest(AgentOptions.Version), authenticate: true, cancellationToken)!;

    public Task<ScanUploadResponse> UploadScanAsync(ScanUploadRequest request, CancellationToken cancellationToken) =>
        SendAsync<ScanUploadResponse>(HttpMethod.Post, "api/agent/environment/scan", request, authenticate: true, cancellationToken)!;

    public Task<ResumeResponse> ResumeAsync(DateTime bootedAt, CancellationToken cancellationToken) =>
        SendAsync<ResumeResponse>(HttpMethod.Post, "api/agent/tasks/resume", new ResumeRequest(bootedAt), authenticate: true, cancellationToken)!;

    public Task<CleanupRequest> GetCleanupAsync(CancellationToken cancellationToken) =>
        SendAsync<CleanupRequest>(HttpMethod.Get, "api/agent/cleanup", null, authenticate: true, cancellationToken)!;

    public Task FinishCleanupAsync(CleanupResult result, CancellationToken cancellationToken) =>
        SendAsync<object>(HttpMethod.Post, "api/agent/cleanup", result, authenticate: true, cancellationToken);

    /// <summary>Returns null when no approved task is eligible.</summary>
    public Task<AgentTask?> NextTaskAsync(CancellationToken cancellationToken) =>
        SendAsync<AgentTask>(HttpMethod.Get, "api/agent/tasks/next", null, authenticate: true, cancellationToken);

    public Task SubmitResultAsync(int taskId, TaskResultRequest result, CancellationToken cancellationToken) =>
        SendAsync<object>(HttpMethod.Post, $"api/agent/tasks/{taskId}/result", result, authenticate: true, cancellationToken);

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, bool authenticate,
        CancellationToken cancellationToken) where T : class
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        if (authenticate)
        {
            var credential = _store.Load()
                ?? throw new BackendException(HttpStatusCode.Unauthorized, "This computer is not paired.");
            request.Headers.Add(DeviceHeaders.DeviceId, credential.DeviceId.ToString());
            request.Headers.Add(DeviceHeaders.DeviceKey, credential.DeviceKey);
        }

        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new BackendException(response.StatusCode, await ReadErrorAsync(response, cancellationToken));
        }

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorBody>(cancellationToken);
            if (!string.IsNullOrWhiteSpace(error?.Message))
            {
                return error.Message;
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException)
        {
            // The body was not the API's error shape; the status code is reported instead.
        }

        return $"The server returned {(int)response.StatusCode} {response.ReasonPhrase}.";
    }

    private record ErrorBody(string? Message);
}
