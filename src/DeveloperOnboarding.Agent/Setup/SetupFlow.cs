using System.Runtime.InteropServices;

namespace DeveloperOnboarding.Agent.Setup;

/// <summary>The interactive steps of installing and connecting the packaged agent.</summary>
public static class SetupFlow
{
    public static readonly string[] Flags = ["--replace", "--background", "--connect", "--uninstall", "--install", "--server"];

    /// <summary>Installs the agent and hands over to the installed copy. Returns the exit code.</summary>
    public static int RunSetup(string serverUrl)
    {
        Console.Title = "Developer Onboarding Agent Setup";
        Console.WriteLine("Developer Onboarding Agent");
        Console.WriteLine($"Server: {serverUrl}");
        Console.WriteLine();
        if (!AgentOptions.IsSecureServerUrl(serverUrl))
        {
            Console.WriteLine("This setup has an invalid server address. Ask your administrator for a new one.");
            Pause();
            return 1;
        }

        Console.Write("Install the agent for your Windows account? It starts automatically when you sign in. [Y/n] ");
        if (string.Equals(Console.ReadLine()?.Trim(), "n", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        try
        {
            AgentInstaller.Install(Environment.ProcessPath!, serverUrl);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException)
        {
            Console.WriteLine($"The agent could not be installed: {ex.Message}");
            Pause();
            return 1;
        }

        Console.WriteLine("Installed.");
        using var installed = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AgentInstaller.InstalledExe, "--connect")
        {
            UseShellExecute = false,
            WorkingDirectory = AgentInstaller.InstallFolder
        })!;
        installed.WaitForExit();
        return installed.ExitCode;
    }

    public static void HideConsole()
    {
        var window = GetConsoleWindow();
        if (window != IntPtr.Zero)
        {
            ShowWindow(window, 0);
        }
    }

    public static void Pause()
    {
        if (!Console.IsInputRedirected)
        {
            Console.WriteLine("Press Enter to close.");
            Console.ReadLine();
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
}
