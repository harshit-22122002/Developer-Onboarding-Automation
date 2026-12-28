using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>The only scripts that exist. They ship with the agent and are never downloaded.</summary>
public enum AgentScript
{
    InstallSoftware,
    CloneRepository,
    InstallDependencies,
    SetSetting,
    CheckEnvFile
}

public interface IScriptRunner
{
    Task<ProcessResult> RunAsync(AgentScript script, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken);
}

public class PowerShellExecutionService : IScriptRunner
{
    private static readonly IReadOnlyDictionary<AgentScript, string> Files = new Dictionary<AgentScript, string>
    {
        [AgentScript.InstallSoftware] = "Install-Software.ps1",
        [AgentScript.CloneRepository] = "Clone-Repository.ps1",
        [AgentScript.InstallDependencies] = "Install-Dependencies.ps1",
        [AgentScript.SetSetting] = "Set-Setting.ps1",
        [AgentScript.CheckEnvFile] = "Check-EnvFile.ps1"
    };

    private readonly IProcessRunner _runner;
    private readonly TimeSpan _timeout;

    public PowerShellExecutionService(IProcessRunner runner, IOptions<AgentOptions> options)
    {
        _runner = runner;
        _timeout = TimeSpan.FromMinutes(options.Value.CommandTimeoutMinutes);
    }

    public Task<ProcessResult> RunAsync(AgentScript script, IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
            "-File", Path.Combine(AppContext.BaseDirectory, "Scripts", Files[script])
        };
        foreach (var (name, value) in parameters)
        {
            arguments.Add($"-{name}");
            arguments.Add(value);
        }

        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        return _runner.RunAsync(powershell, arguments, _timeout, cancellationToken);
    }
}
