using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;

namespace DeveloperOnboarding.Api.Services.Notifications;

public record MailerEndpoint(Uri Url, string Token);

/// <summary>Starts and stops a local Nodemailer process for development.</summary>
public sealed class LocalMailer : IDisposable
{
    private static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);
    private const int StopTimeoutMilliseconds = 3000;

    private readonly IHostEnvironment _environment;
    private readonly ILogger<LocalMailer> _logger;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private Process? _process;
    private DateTime _nextStart = DateTime.MinValue;
    private bool _warned;

    public LocalMailer(IHostEnvironment environment, ILogger<LocalMailer> logger)
    {
        _environment = environment;
        _logger = logger;
    }

    public MailerEndpoint? Endpoint { get; private set; }

    public async Task<bool> EnsureRunningAsync(CancellationToken cancellationToken)
    {
        await _startLock.WaitAsync(cancellationToken);
        try
        {
            if (_process is { HasExited: false } && Endpoint is not null)
            {
                return true;
            }

            if (DateTime.UtcNow < _nextStart)
            {
                return false;
            }

            _nextStart = DateTime.UtcNow + RestartDelay;
            return await StartAsync(cancellationToken);
        }
        finally
        {
            _startLock.Release();
        }
    }

    private async Task<bool> StartAsync(CancellationToken cancellationToken)
    {
        Stop();
        var folder = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "..", "mailer"));
        if (!File.Exists(Path.Combine(folder, "server.mjs")) || !Directory.Exists(Path.Combine(folder, "node_modules", "nodemailer")))
        {
            WarnOnce("The Nodemailer service is not installed. Run \"npm install\" in the mailer folder. Emails stay queued.");
            return false;
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Process { StartInfo = CreateStartInfo(folder, token), EnableRaisingEvents = true };
        process.OutputDataReceived += (_, line) => ReadOutput(line.Data, ready);
        process.ErrorDataReceived += (_, line) => ReadError(line.Data);
        process.Exited += (_, _) => ready.TrySetCanceled();

        try
        {
            process.Start();
        }
        catch (Win32Exception)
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
            var port = await ready.Task.WaitAsync(StartTimeout, cancellationToken);
            Endpoint = new MailerEndpoint(new Uri($"http://127.0.0.1:{port}/"), token);
            return true;
        }
        catch (Exception exception) when (exception is TimeoutException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning("The Nodemailer service did not start. Emails stay queued.");
            Stop();
            return false;
        }
    }

    private static ProcessStartInfo CreateStartInfo(string folder, string token)
    {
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
        start.Environment["MAILER_TOKEN"] = token;
        start.Environment["MAILER_HOST"] = "127.0.0.1";
        start.Environment["MAILER_PORT"] = "0";
        start.Environment["MAILER_PARENT"] = "true";
        // Preview is only a fallback: SMTP settings in mailer/.env still take precedence.
        start.Environment["MAILER_PREVIEW"] = "true";
        return start;
    }

    private void ReadOutput(string? line, TaskCompletionSource<int> ready)
    {
        if (line is null)
        {
            return;
        }

        if (line.Split(' ') is ["MAILER_READY", var port, var mode] && int.TryParse(port, out var number))
        {
            _logger.LogInformation("Nodemailer service started in {Mode} mode", mode);
            ready.TrySetResult(number);
            return;
        }

        _logger.LogInformation("Mailer: {Line}", line);
    }

    private void ReadError(string? line)
    {
        if (line is { Length: > 0 } && line.StartsWith("Error", StringComparison.Ordinal))
        {
            _logger.LogWarning("Mailer: {Line}", line);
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

    private void Stop()
    {
        Endpoint = null;
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.Close();
                if (!_process.WaitForExit(StopTimeoutMilliseconds))
                {
                    _process.Kill(true);
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or Win32Exception)
        {
            _logger.LogDebug(exception, "The Nodemailer service had already stopped");
        }

        _process.Dispose();
        _process = null;
    }

    public void Dispose() => Stop();
}
