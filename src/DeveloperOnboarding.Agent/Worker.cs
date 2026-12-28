using System.Net;
using DeveloperOnboarding.Agent.Communication;
using DeveloperOnboarding.Agent.Execution;
using DeveloperOnboarding.Agent.Registration;
using DeveloperOnboarding.Agent.Scanning;
using DeveloperOnboarding.Agent.Setup;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent;

/// <summary>Heartbeats and polls the backend; scans when asked and executes approved tasks one at a time.</summary>
public class Worker : BackgroundService
{
    private readonly BackendClient _backend;
    private readonly EnvironmentScanner _scanner;
    private readonly AutomationExecutor _executor;
    private readonly ResultReporter _reporter;
    private readonly DeviceCredentialStore _store;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly AgentOptions _options;
    private readonly ILogger<Worker> _logger;
    private volatile bool _scanRequested = true;
    private bool _resumed;
    private readonly SemaphoreSlim _cleanupGate = new(1, 1);
    private bool _cleanedUp;

    public Worker(BackendClient backend, EnvironmentScanner scanner, AutomationExecutor executor, ResultReporter reporter,
        DeviceCredentialStore store, IHostApplicationLifetime lifetime, IOptions<AgentOptions> options, ILogger<Worker> logger)
    {
        _backend = backend;
        _scanner = scanner;
        _executor = executor;
        _reporter = reporter;
        _store = store;
        _lifetime = lifetime;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.DryRun)
        {
            _logger.LogWarning("Dry run is on: approved tasks are reported as Skipped and nothing is changed.");
        }

        // Heartbeats run separately so a long installation does not make the device look offline.
        await Task.WhenAll(
            RepeatAsync(HeartbeatAsync, _options.HeartbeatSeconds, stoppingToken),
            RepeatAsync(PollAsync, _options.PollSeconds, stoppingToken));
    }

    private async Task HeartbeatAsync(CancellationToken cancellationToken)
    {
        if ((await _backend.HeartbeatAsync(cancellationToken)).ScanRequested)
        {
            _scanRequested = true;
        }
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        await _reporter.FlushAsync(cancellationToken);
        if (!_resumed)
        {
            await ResumeAfterRestartAsync(cancellationToken);
            _resumed = true;
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            if (_scanRequested)
            {
                var scan = await _scanner.ScanAsync(cancellationToken);
                var response = await _backend.UploadScanAsync(scan, cancellationToken);
                _scanRequested = false;
                _logger.LogInformation("Environment scan {ScanId} uploaded", response.ScanId);
            }

            var task = await _backend.NextTaskAsync(cancellationToken);
            if (task is null)
            {
                return;
            }

            using var busy = AgentBusy.Mark();
            var result = await _executor.ExecuteAsync(task, cancellationToken);
            await _reporter.ReportAsync(task.TaskId, result, cancellationToken);
            if (result.RestartRequired)
            {
                _logger.LogWarning("Restart Windows to finish '{Title}'. Setup continues after the restart.", task.Title);
            }

            _scanRequested |= result.Status == TaskStates.Completed
                && task.ActionType is TaskActions.InstallSoftware or TaskActions.UpdateSoftware;
        }
    }

    private async Task ResumeAfterRestartAsync(CancellationToken cancellationToken)
    {
        var bootedAt = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        try
        {
            var response = await _backend.ResumeAsync(bootedAt, cancellationToken);
            if (response.Resumed > 0)
            {
                _logger.LogInformation("Continuing {Count} task(s) after the restart", response.Resumed);
            }
            else if (response.WaitingForRestart)
            {
                _logger.LogWarning("Setup is waiting for Windows to restart.");
            }
        }
        catch (BackendException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            _logger.LogDebug("The server does not support resuming after a restart");
        }
    }

    /// <summary>Removes project secrets when the developer was offboarded. False when the server should be asked again.</summary>
    private async Task<bool> CleanUpOnceAsync(CancellationToken cancellationToken)
    {
        await _cleanupGate.WaitAsync(CancellationToken.None);
        try
        {
            if (_cleanedUp)
            {
                return true;
            }

            try
            {
                var request = await _backend.GetCleanupAsync(cancellationToken);
                var result = _executor.CleanUp(request.Folders ?? new());
                await _backend.FinishCleanupAsync(result, cancellationToken);
                if (!result.Succeeded)
                {
                    _logger.LogWarning("Offboarding cleanup did not finish: {Note}", result.Note);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.HeartbeatSeconds)), CancellationToken.None);
                    return false;
                }

                _logger.LogWarning("Offboarding removed {Count} project variables from this computer.", result.RemovedVariables);
            }
            catch (BackendException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            {
                // Nothing to clean up.
            }

            _cleanedUp = true;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Offboarding cleanup could not finish, retrying");
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.HeartbeatSeconds)), CancellationToken.None);
            return false;
        }
        finally
        {
            _cleanupGate.Release();
        }
    }

    private async Task RepeatAsync(Func<CancellationToken, Task> action, int seconds, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await action(stoppingToken);
            }
            catch (BackendException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                if (!await CleanUpOnceAsync(stoppingToken))
                {
                    continue;
                }

                _logger.LogError("This device is no longer authorised. Generate a new pairing code and run the agent with --pair CODE.");
                _store.Delete();
                _reporter.Clear();
                _lifetime.StopApplication();
                return;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested && ex is BackendException or HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning("Backend communication failed, retrying: {Message}", ex.Message);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "The Local Agent hit an unexpected error and will retry");
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, seconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
