using System.Diagnostics;

namespace DeveloperOnboarding.Tests.Unit;

/// <summary>Runs the agent's real PowerShell scripts against throw-away folders.</summary>
public sealed class ScriptTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("doa-scripts-").FullName;

    [Fact]
    public void A_clone_is_checked_instead_of_trusted()
    {
        var source = Path.Combine(_root, "source");
        Git("init", "--initial-branch=main", source);
        Git("-C", source, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "--allow-empty", "-m", "first");
        var destination = Path.Combine(_root, "clone");
        // Left behind by an interrupted attempt.
        Directory.CreateDirectory(Path.Combine(destination + ".partial", ".git"));

        Assert.Equal(0, Clone(source, "main", destination).ExitCode);
        Assert.False(Directory.Exists(destination + ".partial"));
        Assert.Equal(0, Clone(source, "main", destination).ExitCode);

        var wrongBranch = Clone(source, "develop", destination);
        Assert.Equal(1, wrongBranch.ExitCode);
        Assert.Contains("is on branch", wrongBranch.Error);
    }

    [Fact]
    public void An_unfinished_clone_is_not_reported_as_cloned()
    {
        var destination = Path.Combine(_root, "half");
        Git("init", destination);
        Git("-C", destination, "remote", "add", "origin", "https://example.test/repo.git");

        var result = Clone("https://example.test/repo.git", "main", destination);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("unfinished clone", result.Error);
    }

    [Theory]
    [InlineData("Set-Setting.ps1", "-Key", "git.longpaths")]
    [InlineData("Install-Dependencies.ps1", "-Type", "Npm")]
    [InlineData("Install-Dependencies.ps1", "-Type", "DotNet")]
    public void A_missing_tool_fails_the_task(string script, string name, string value)
    {
        File.WriteAllText(Path.Combine(_root, "package.json"), "{}");
        File.WriteAllText(Path.Combine(_root, "app.csproj"), "<Project />");
        var arguments = script.StartsWith("Install") ? new[] { name, value, "-Directory", _root } : new[] { name, value };

        // Only Windows' own folder is on PATH, so git, npm and dotnet cannot be found.
        var result = Script(script, Environment.SystemDirectory, arguments);

        Assert.Equal(1, result.ExitCode);
        Assert.Matches("not installed|was not found", result.Error);
    }

    [Theory]
    [InlineData("Npm", "No package.json")]
    [InlineData("DotNet", "No .NET project")]
    [InlineData("Python", "No requirements.txt")]
    [InlineData("Yarn", "No package.json")]
    [InlineData("Pnpm", "No package.json")]
    [InlineData("Maven", "No pom.xml")]
    [InlineData("Gradle", "No build.gradle")]
    public void A_missing_dependency_file_fails_the_task(string type, string expected)
    {
        var result = Script("Install-Dependencies.ps1", null, "-Type", type, "-Directory", _root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains(expected, result.Error);
    }

    [Fact]
    public void A_tracked_env_file_is_refused()
    {
        Git("init", _root);
        File.WriteAllText(Path.Combine(_root, ".env"), "A=1");
        Assert.Equal(0, Script("Check-EnvFile.ps1", null, "-Directory", _root).ExitCode);

        Git("-C", _root, "add", ".env");
        var result = Script("Check-EnvFile.ps1", null, "-Directory", _root);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("tracked by Git", result.Error);
    }

    [Fact]
    public void Git_identity_fills_only_missing_values()
    {
        var config = Path.Combine(_root, "gitconfig");
        File.WriteAllText(config, "[user]\n\tname = Existing Name\n");
        var start = Start("Set-GitIdentity.ps1", "-Name", "Asha Rao", "-Email", "asha@company.test");
        start.Environment["GIT_CONFIG_GLOBAL"] = config;

        var result = Run(start);

        Assert.True(result.ExitCode == 0, result.Error);
        var saved = File.ReadAllText(config);
        Assert.Contains("Existing Name", saved);
        Assert.Contains("asha@company.test", saved);
    }

    [Fact]
    public void An_ssh_key_is_created_once_and_reused()
    {
        var folder = Path.Combine(_root, "ssh");
        var created = Run(Start("New-SshKey.ps1", "-Email", "asha@company.test", "-Folder", folder));
        Assert.True(created.ExitCode == 0, created.Error);
        var key = File.ReadAllText(Path.Combine(folder, "id_ed25519"));

        var reused = Run(Start("New-SshKey.ps1", "-Email", "asha@company.test", "-Folder", folder));

        Assert.True(reused.ExitCode == 0, reused.Error);
        Assert.Equal(key, File.ReadAllText(Path.Combine(folder, "id_ed25519")));
    }

    [Fact]
    public void Repository_access_is_checked_before_cloning()
    {
        var source = Path.Combine(_root, "remote");
        Git("init", "--initial-branch=main", source);
        Git("-C", source, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "--allow-empty", "-m", "first");
        (int ExitCode, string Error) Check(string url, string branch) =>
            Script("Test-RepositoryAccess.ps1", null, "-Url", url, "-Branch", branch, "-SshFolder", _root);

        Assert.Equal(0, Check(source, "main").ExitCode);
        Assert.Contains("has no branch", Check(source, "develop").Error);
        Assert.Contains("Repository access check failed", Check(Path.Combine(_root, "missing"), "main").Error);
    }

    private static ProcessStartInfo Start(string script, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"));
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File",
            Path.Combine(AppContext.BaseDirectory, "Scripts", script) }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private (int ExitCode, string Error) Clone(string url, string branch, string destination) =>
        Script("Clone-Repository.ps1", null, "-Url", url, "-Branch", branch, "-Destination", destination);

    private static (int ExitCode, string Error) Script(string script, string? path, params string[] arguments)
    {
        var start = Start(script, arguments);
        if (path is not null)
        {
            start.Environment["PATH"] = path;
        }

        return Run(start);
    }

    private static void Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git");
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var result = Run(start);
        Assert.True(result.ExitCode == 0, result.Error);
    }

    private static (int ExitCode, string Error) Run(ProcessStartInfo start)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        output.Wait();
        return (process.ExitCode, error);
    }

    public void Dispose()
    {
        // Git marks its object files read-only.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }
}
