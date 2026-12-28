using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace DeveloperOnboarding.Agent.Execution;

public record ProcessResult(int ExitCode, string Output, string Error);

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>Starts a program with an argument list (no shell string is ever composed) and collects its output.</summary>
public class ProcessRunner : IProcessRunner
{
    public const int TimedOut = -2;
    private const int MaxOutput = 15000;
    private static readonly TimeSpan OutputGrace = TimeSpan.FromSeconds(5);

    public async Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> arguments, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // Software installed a moment ago is only visible through a freshly read PATH.
        start.Environment["PATH"] = CommandLocator.SearchPathWithFallbacks();
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            return new ProcessResult(-1, string.Empty, ex.Message);
        }

        process.StandardInput.Close();
        var output = new StringBuilder();
        var error = new StringBuilder();
        var reading = Task.WhenAll(ReadAsync(process.StandardOutput, output), ReadAsync(process.StandardError, error));

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
            {
                // The process ended on its own, or part of it could not be stopped.
            }

            cancellationToken.ThrowIfCancellationRequested();
            await Task.WhenAny(reading, Task.Delay(OutputGrace, cancellationToken));
            var errors = Tail(error);
            var timedOut = $"Timed out after {timeout.TotalMinutes:0.#} minutes.";
            return new ProcessResult(TimedOut, Tail(output), errors.Length == 0 ? timedOut : $"{timedOut}\n{errors}");
        }

        // A background process started by an installer can keep the pipes open long after the command has finished.
        await Task.WhenAny(reading, Task.Delay(OutputGrace, cancellationToken));
        return new ProcessResult(process.ExitCode, Tail(output), Tail(error));
    }

    private static async Task ReadAsync(StreamReader reader, StringBuilder text)
    {
        var buffer = new char[4096];
        try
        {
            int count;
            while ((count = await reader.ReadAsync(buffer)) > 0)
            {
                lock (text)
                {
                    text.Append(buffer, 0, count);
                    if (text.Length > MaxOutput * 2)
                    {
                        text.Remove(0, text.Length - MaxOutput);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The process was disposed while something else still held the pipe.
        }
    }

    private static string Tail(StringBuilder builder)
    {
        string text;
        lock (builder)
        {
            text = builder.ToString();
        }

        return text.Length <= MaxOutput ? text.Trim() : text[^MaxOutput..].Trim();
    }
}
