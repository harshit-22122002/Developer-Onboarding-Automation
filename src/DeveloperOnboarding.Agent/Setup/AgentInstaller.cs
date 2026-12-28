using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace DeveloperOnboarding.Agent.Setup;

/// <summary>Installs the single-file agent for the current user and starts it when they sign in to Windows.</summary>
public static class AgentInstaller
{
    public const string SetupPrefix = "DevOnboardingAgentSetup";
    private const string AppName = "Developer Onboarding Agent";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DevOnboardingAgent";
    private const string RunValue = "DevOnboardingAgent";

    public static string InstallFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DevOnboardingAgent");

    public static string InstalledExe => Path.Combine(InstallFolder, "DevOnboardingAgent.exe");

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");

    public static string? BuiltInServerUrl => typeof(AgentInstaller).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(item => item.Key == "AgentServerUrl")?.Value;

    public static bool IsSetup(string? processPath) =>
        processPath is not null && Path.GetFileName(processPath).StartsWith(SetupPrefix, StringComparison.OrdinalIgnoreCase);

    public static void Install(string source, string serverUrl)
    {
        EnsureIdle();
        StopRunning();
        Directory.CreateDirectory(InstallFolder);
        File.Copy(source, InstalledExe, overwrite: true);
        var settings = new { Agent = new { ServerUrl = serverUrl } };
        File.WriteAllText(Path.Combine(InstallFolder, "appsettings.json"),
            JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));

        using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            run.SetValue(RunValue, $"\"{InstalledExe}\" --background");
        }

        using (var uninstall = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            uninstall.SetValue("DisplayName", AppName);
            uninstall.SetValue("DisplayVersion", AgentOptions.Version);
            uninstall.SetValue("Publisher", "Developer Onboarding");
            uninstall.SetValue("InstallLocation", InstallFolder);
            uninstall.SetValue("DisplayIcon", InstalledExe);
            uninstall.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
            uninstall.SetValue("NoModify", 1, RegistryValueKind.DWord);
            uninstall.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        CreateShortcut();
    }

    public static void Uninstall()
    {
        EnsureIdle();
        StopRunning();
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            run?.DeleteValue(RunValue, throwOnMissingValue: false);
        }

        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        File.Delete(ShortcutPath);
        if (!Directory.Exists(InstallFolder))
        {
            return;
        }

        // The running uninstaller cannot delete itself, so a short-lived shell removes the folder afterwards.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{InstallFolder}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath()
        };
        Process.Start(start)?.Dispose();
    }

    public static void StartInBackground()
    {
        var start = new ProcessStartInfo(InstalledExe, "--background")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = InstallFolder
        };
        Process.Start(start)?.Dispose();
    }

    public static void EnsureIdle()
    {
        if (AgentBusy.IsTaskRunning())
        {
            throw new InvalidOperationException("The agent is running a setup task. Wait for it to finish, then try again.");
        }
    }

    /// <summary>Stops the installed agent, so it can be updated or paired again.</summary>
    public static void StopRunning()
    {
        EnsureIdle();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(InstalledExe)))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId || !IsInstalled(process))
                {
                    continue;
                }

                process.Kill(entireProcessTree: false);
                process.WaitForExit(10_000);
            }
        }
    }

    private static bool IsInstalled(Process process)
    {
        try
        {
            return string.Equals(process.MainModule?.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static void CreateShortcut()
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
        {
            return;
        }

        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            var shortcut = shell.CreateShortcut(ShortcutPath);
            shortcut.TargetPath = InstalledExe;
            shortcut.Arguments = "--connect";
            shortcut.WorkingDirectory = InstallFolder;
            shortcut.Description = "Pair or restart the Developer Onboarding Agent";
            shortcut.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
