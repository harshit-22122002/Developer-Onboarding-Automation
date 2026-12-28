using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>The only scripts that exist. They ship with the agent and are never downloaded.</summary>
public enum AgentScript
{
    InstallSoftware,
    CloneRepository,
    InstallDependencies,
    SetSetting,
    CheckEnvFile,
    SetGitIdentity,
    NewSshKey,
    TestRepositoryAccess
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
        [AgentScript.CheckEnvFile] = "Check-EnvFile.ps1",
        [AgentScript.SetGitIdentity] = "Set-GitIdentity.ps1",
        [AgentScript.NewSshKey] = "New-SshKey.ps1",
        [AgentScript.TestRepositoryAccess] = "Test-RepositoryAccess.ps1"
    };

    private readonly IProcessRunner _runner;
    private readonly TimeSpan _timeout;
    private readonly string _scriptFolder;

    public PowerShellExecutionService(IProcessRunner runner, IOptions<AgentOptions> options)
    {
        _runner = runner;
        _timeout = TimeSpan.FromMinutes(options.Value.CommandTimeoutMinutes);
        _scriptFolder = Path.Combine(options.Value.ResolvedDataDirectory, "scripts");
    }

    /// <summary>The installer is a single file, so its scripts are written out from the copy built into the agent.</summary>
    public string GetScriptPath(AgentScript script)
    {
        var name = Files[script];
        var shipped = Path.Combine(AppContext.BaseDirectory, "Scripts", name);
        if (File.Exists(shipped))
        {
            return shipped;
        }

        return ExtractScript(name);
    }

    public string ExtractScript(string name)
    {
        using var resource = typeof(PowerShellExecutionService).Assembly.GetManifestResourceStream($"Scripts.{name}")
            ?? throw new InvalidOperationException($"The script {name} is missing from the agent.");
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        var content = buffer.ToArray();
        var path = Path.Combine(_scriptFolder, name);
        // Rewritten whenever it differs, so an edited copy is never run.
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
        {
            Directory.CreateDirectory(_scriptFolder);
            File.WriteAllBytes(path, content);
        }

        return path;
    }

    public Task<ProcessResult> RunAsync(AgentScript script, IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
            "-File", GetScriptPath(script)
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
