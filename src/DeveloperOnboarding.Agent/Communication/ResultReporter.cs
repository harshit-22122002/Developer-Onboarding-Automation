using System.Net;
using System.Text.Json;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Communication;

/// <summary>Writes each result to disk before sending it, so a network failure never loses it.</summary>
public class ResultReporter
{
    private readonly BackendClient _backend;
    private readonly ILogger<ResultReporter> _logger;
    private readonly string _outbox;

    public ResultReporter(BackendClient backend, IOptions<AgentOptions> options, ILogger<ResultReporter> logger)
    {
        _backend = backend;
        _logger = logger;
        _outbox = Path.Combine(options.Value.ResolvedDataDirectory, "outbox");
    }

    public async Task ReportAsync(int taskId, TaskResultRequest result, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_outbox);
        // Written in one step, so a power cut cannot leave half a result behind.
        var path = Path.Combine(_outbox, $"{taskId}.json");
        await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(result), cancellationToken);
        File.Move(path + ".tmp", path, overwrite: true);
        await FlushAsync(cancellationToken);
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_outbox))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(_outbox, "*.json"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var taskId))
            {
                continue;
            }

            var result = Parse(await File.ReadAllTextAsync(file, cancellationToken));
            if (result is null)
            {
                _logger.LogWarning("The stored result for task {TaskId} is unreadable and was set aside.", taskId);
                File.Move(file, file + ".bad", overwrite: true);
                continue;
            }

            try
            {
                await _backend.SubmitResultAsync(taskId, result, cancellationToken);
                _logger.LogInformation("Result for task {TaskId} reported: {Status}", taskId, result.Status);
            }
            catch (BackendException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.BadRequest)
            {
                _logger.LogWarning("Server rejected the result for task {TaskId}: {Message}", taskId, ex.Message);
            }

            File.Delete(file);
        }
    }

    private static TaskResultRequest? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<TaskResultRequest>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (Directory.Exists(_outbox))
        {
            Directory.Delete(_outbox, recursive: true);
        }
    }
}
