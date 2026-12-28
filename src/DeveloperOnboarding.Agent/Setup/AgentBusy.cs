using System.Diagnostics;

namespace DeveloperOnboarding.Agent.Setup;

/// <summary>Marks that the installed agent is in the middle of a task, so setup must not kill it.</summary>
public static class AgentBusy
{
    public static string MarkerPath =>
        Path.Combine(new AgentOptions().ResolvedDataDirectory, "task.running");

    public static IDisposable Mark()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
        File.WriteAllText(MarkerPath, Environment.ProcessId.ToString());
        return new ClearMarker();
    }

    public static bool IsTaskRunning()
    {
        if (!File.Exists(MarkerPath))
        {
            return false;
        }

        if (!int.TryParse(File.ReadAllText(MarkerPath).Trim(), out var processId))
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private sealed class ClearMarker : IDisposable
    {
        public void Dispose()
        {
            try
            {
                File.Delete(MarkerPath);
            }
            catch (IOException)
            {
            }
        }
    }
}
