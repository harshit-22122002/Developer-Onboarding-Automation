namespace DeveloperOnboarding.Agent.Execution;

/// <summary>Explains common winget and Windows Installer exit codes.</summary>
public static class InstallerFailures
{
    private static readonly uint[] RestartCodes = [0x8A150109, 0x8A15010A, 0x8A15010B, 3010, 1641];
    private static readonly uint[] CancelledCodes = [0x8A15010C, 0x800704C7, 1602, 1223];

    public static bool NeedsRestart(ProcessResult process) =>
        RestartCodes.Contains(unchecked((uint)process.ExitCode))
        || $"{process.Output}\n{process.Error}".Contains("Restart your PC to finish installation", StringComparison.OrdinalIgnoreCase);

    public static string? Explain(string name, ProcessResult process)
    {
        var code = unchecked((uint)process.ExitCode);
        var text = $"{process.Output}\n{process.Error}";
        bool Has(string phrase) => text.Contains(phrase, StringComparison.OrdinalIgnoreCase);

        if (NeedsRestart(process))
        {
            return $"{name} needs a restart. Restart Windows to finish the installation.";
        }

        if (CancelledCodes.Contains(code) || Has("cancelled by the user") || Has("canceled by the user"))
        {
            return $"The installation of {name} was stopped because the permission prompt was declined or the installer was cancelled.";
        }

        return code switch
        {
            0x8A150105 => $"Not enough disk space to install {name}.",
            0x8A150101 or 0x8A150103 or 0x8A150111 => $"{name} is in use. Close it, then retry.",
            0x8A150102 or 1618 => "Another installation is already running. Wait for it to finish, then retry.",
            0x8A150107 => $"Installing {name} needs a network connection.",
            0x8A150014 => $"The approved source has no package for this {name} version.",
            0x8A15010F => $"Your organisation's policy blocks installing {name}. Contact IT.",
            0x8A15010D => $"Another version of {name} is already installed.",
            0x8A15010E => $"A newer version of {name} is installed. Uninstall it first, then retry.",
            _ => null
        };
    }
}
