using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services.AI;

/// <summary>Explains common task failures from their log when the AI is unavailable.</summary>
public static class ErrorRules
{
    private sealed record Rule(string[] Phrases, string Cause, string Step);

    /// <summary>Checked in order, so more specific rules come first.</summary>
    private static readonly Rule[] Rules =
    [
        new(["tracked by git"],
            "The repository already tracks its .env file in Git.",
            "Ask an administrator to remove .env from version control before storing secrets in it."),
        new(["restart windows", "reboot"],
            "Windows needs a restart to finish the installation.",
            "Restart the computer, start the Local Agent and retry."),
        new(["permission prompt was declined", "cancelled by the user", "canceled by the user"],
            "The Windows administrator prompt was declined.",
            "Retry and accept the prompt, or ask IT to install the tool."),
        new(["disk space", "not enough space", "no space left"],
            "The computer does not have enough free disk space.",
            "Free up disk space, then retry."),
        new(["repository access check failed"],
            "This computer cannot access the private repository.",
            "Ask for access to the repository, sign in to Git or add your SSH public key to the Git host, then retry."),
        new(["no package.json", "no .net project", "no requirements.txt", "no pom.xml", "no build.gradle"],
            "The dependency file is not in the configured folder.",
            "Ask an administrator to set the repository's working folder."),
        new(["verification failed"],
            "The installed version still does not match the project requirement.",
            "Install the required version. If a newer version is already installed, uninstall it first, then scan again."),
        new(["access is denied", "permission", "administrator", "elevat", "0x80070005"],
            "The operation needed permissions that were not granted.",
            "Approve the Windows administrator prompt, or ask IT to install the tool."),
        new(["could not resolve", "unable to access", "timed out", "network", "ETIMEDOUT", "ENOTFOUND", "0x80072ee"],
            "The computer could not reach the download or repository server.",
            "Check the internet connection, VPN and proxy settings."),
        new(["authentication failed", "could not read username", "repository not found", "403"],
            "The repository rejected the credentials for this account.",
            "Sign in to Git for this repository and confirm your access."),
        new(["no package found", "no applicable", "not recognized", "not found"],
            "A required tool or package could not be found.",
            "Confirm the prerequisite tool is installed and available on PATH, then restart the agent.")
    ];

    public static ErrorAdvice Advise(int? exitCode, string log)
    {
        var (cause, step) = Explain(exitCode, log);
        return new ErrorAdvice(cause, new List<string>
        {
            step,
            "Check the installation log for the first error.",
            "Retry the task after fixing the cause. A retry needs a new approval."
        });
    }

    private static (string Cause, string Step) Explain(int? exitCode, string log)
    {
        if (exitCode == EnvConflict.ExitCode)
        {
            return ("The .env file on this computer has values that differ from the project's.",
                "Keep your values by editing .env to match, or choose to overwrite them when retrying.");
        }

        var rule = Rules.FirstOrDefault(candidate =>
            candidate.Phrases.Any(phrase => log.Contains(phrase, StringComparison.OrdinalIgnoreCase)));
        return rule is null
            ? ($"The process exited with code {exitCode?.ToString() ?? "unknown"}.", "Read the task log for the first error line.")
            : (rule.Cause, rule.Step);
    }
}
