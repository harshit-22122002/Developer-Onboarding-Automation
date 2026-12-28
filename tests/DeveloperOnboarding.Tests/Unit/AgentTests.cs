using DeveloperOnboarding.Agent;
using DeveloperOnboarding.Agent.Execution;
using DeveloperOnboarding.Agent.Scanning;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Tests.Unit;

public class AgentTests
{
    private static AgentTask Task(string action, string? software = null, string? version = null, string? rule = null,
        string? url = null, string? branch = null, string? project = null, string? repository = null, string? setting = null) =>
        new(1, action, "Test task", software, version, rule, url, branch, project, repository, null, setting, null);

    [Fact]
    public void Unknown_actions_and_software_are_refused()
    {
        Assert.NotNull(TaskValidator.Validate(Task("RunCommand")));
        Assert.NotNull(TaskValidator.Validate(Task(TaskActions.InstallSoftware, "malware", "1.0", VersionRules.Minimum)));
        Assert.NotNull(TaskValidator.Validate(Task(TaskActions.ConfigureSetting, setting: "registry.anything")));
        Assert.Null(TaskValidator.Validate(Task(TaskActions.InstallSoftware, SoftwareCatalog.Git, "1.0", VersionRules.Latest)));
    }

    [Fact]
    public void Clone_tasks_cannot_escape_the_workspace()
    {
        const string url = "https://github.com/a/b.git";
        Assert.NotNull(TaskValidator.Validate(Task(TaskActions.CloneRepository, url: url, branch: "main", project: "..", repository: "b")));
        Assert.Throws<AgentTaskException>(() => new Workspace(Path.GetTempPath()).Resolve("a", @"..\..\Windows"));
    }

    [Fact]
    public void Dotnet_sdk_list_yields_every_version()
    {
        var versions = VersionDetector.Parse(SoftwareCatalog.FindSoftware(SoftwareCatalog.DotNetSdk)!,
            "8.0.428 [C:\\Program Files\\dotnet\\sdk]\r\n9.0.311 [C:\\Program Files\\dotnet\\sdk]");

        Assert.Equal(new[] { "8.0.428", "9.0.311" }, versions);
    }

    [Theory]
    [InlineData("http://localhost:5003", true)]
    [InlineData("https://onboarding.company.com", true)]
    [InlineData("http://onboarding.company.com", false)]
    public void Device_keys_are_only_sent_over_secure_connections(string url, bool expected)
    {
        Assert.Equal(expected, AgentOptions.IsSecureServerUrl(url));
    }

    [Fact]
    public async Task Dry_run_changes_nothing()
    {
        var scripts = new FakeScripts();
        var executor = Executor(scripts, new FakeDetector(), dryRun: true);

        var result = await executor.ExecuteAsync(Task(TaskActions.InstallSoftware, SoftwareCatalog.Git, "1.0", VersionRules.Latest), default);

        Assert.Equal(TaskStates.Skipped, result.Status);
        Assert.Empty(scripts.Calls);
    }

    [Fact]
    public async Task Install_is_completed_only_when_the_version_is_detected_afterwards()
    {
        var detector = new FakeDetector();
        var scripts = new FakeScripts { OnRun = () => detector.Versions.Add("20.11.1") };
        var executor = Executor(scripts, detector);

        var result = await executor.ExecuteAsync(Task(TaskActions.UpdateSoftware, SoftwareCatalog.NodeJs, "20.x", VersionRules.Exact), default);

        Assert.Equal(TaskStates.Completed, result.Status);
        Assert.Equal("20.11.1", result.DetectedVersion);
        Assert.Equal("OpenJS.NodeJS.20", Assert.Single(scripts.Calls).Parameters["PackageId"]);
    }

    [Theory]
    [InlineData(SoftwareCatalog.NodeJs, "", VersionRules.Latest, "OpenJS.NodeJS.LTS")]
    [InlineData(SoftwareCatalog.DotNetSdk, "10.0", VersionRules.Minimum, "Microsoft.DotNet.SDK.10")]
    [InlineData(SoftwareCatalog.Git, "2.50", VersionRules.Minimum, "Git.Git")]
    [InlineData(SoftwareCatalog.Python, "3.12", VersionRules.Exact, "Python.Python.3.12")]
    [InlineData(SoftwareCatalog.Python, "3.11.x", VersionRules.Minimum, "Python.Python.3.11")]
    [InlineData(SoftwareCatalog.Python, "3.x", VersionRules.Exact, "Python.Python.3.13")]
    [InlineData(SoftwareCatalog.Python, "", VersionRules.Latest, "Python.Python.3.13")]
    [InlineData(SoftwareCatalog.DotNetSdk, "", VersionRules.Latest, "Microsoft.DotNet.SDK.10")]
    [InlineData(SoftwareCatalog.Java, "17", VersionRules.Exact, "EclipseAdoptium.Temurin.17.JDK")]
    [InlineData(SoftwareCatalog.Java, "18", VersionRules.Minimum, "EclipseAdoptium.Temurin.21.JDK")]
    [InlineData(SoftwareCatalog.PostgreSql, "16", VersionRules.Minimum, "PostgreSQL.PostgreSQL.16")]
    [InlineData(SoftwareCatalog.SqlServer, "16", VersionRules.Exact, "Microsoft.SQLServer.2022.Express")]
    [InlineData(SoftwareCatalog.SqlServer, "", VersionRules.Latest, "Microsoft.SQLServer.2025.Express")]
    [InlineData(SoftwareCatalog.VisualStudio, "17", VersionRules.Exact, "Microsoft.VisualStudio.2022.Community")]
    public async Task Tasks_use_the_approved_package_for_the_required_version(
        string software, string version, string rule, string packageId)
    {
        var scripts = new FakeScripts();

        await Executor(scripts, new FakeDetector()).ExecuteAsync(Task(TaskActions.UpdateSoftware, software, version, rule), default);

        Assert.Equal(packageId, Assert.Single(scripts.Calls).Parameters["PackageId"]);
    }

    [Fact]
    public async Task A_newer_node_is_reported_instead_of_running_an_installer_that_would_refuse()
    {
        var detector = new FakeDetector();
        detector.Versions.Add("22.18.0");
        var scripts = new FakeScripts();

        var result = await Executor(scripts, detector).ExecuteAsync(
            Task(TaskActions.UpdateSoftware, SoftwareCatalog.NodeJs, "20.x", VersionRules.Exact), default);

        Assert.Equal(TaskStates.Failed, result.Status);
        Assert.Contains("Uninstall Node.js", result.Error);
        Assert.Empty(scripts.Calls);
    }

    [Theory]
    [InlineData(SoftwareCatalog.Git, "2.45", VersionRules.Exact, "2.45")]
    [InlineData(SoftwareCatalog.NodeJs, "20.x", VersionRules.Exact, "20")]
    [InlineData(SoftwareCatalog.Git, "2.45", VersionRules.Minimum, null)]
    public async Task An_exact_requirement_asks_the_installer_for_that_version(
        string software, string version, string rule, string? expected)
    {
        var scripts = new FakeScripts();

        await Executor(scripts, new FakeDetector()).ExecuteAsync(Task(TaskActions.InstallSoftware, software, version, rule), default);

        Assert.Equal(expected, Assert.Single(scripts.Calls).Parameters.GetValueOrDefault("ExactVersion"));
    }

    [Theory]
    [InlineData(@"C:\Program Files\MySQL\MySQL Server 8.0\bin\mysql.exe  Ver 8.0.44 for Win64 on x86_64", "8.0.44")]
    [InlineData("mysql  Ver 14.14 Distrib 5.7.44, for Win64 (x86_64)", "5.7.44")]
    public void Mysql_version_is_read_after_the_program_path(string output, string expected)
    {
        Assert.Equal(new[] { expected }, VersionDetector.Parse(SoftwareCatalog.FindSoftware(SoftwareCatalog.MySql)!, output));
    }

    [Fact]
    public async Task A_background_process_holding_the_output_does_not_stall_the_agent()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = await new ProcessRunner().RunAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            new[] { "/c", "echo done & start /b ping -n 30 127.0.0.1" }, TimeSpan.FromMinutes(1), default);

        Assert.Contains("done", result.Output);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Took {watch.Elapsed}.");
    }

    [Fact]
    public void Python_launcher_list_yields_every_interpreter()
    {
        var paths = VersionDetector.ParseLauncherPaths(
            " -V:3.13 *        C:\\Python313\\python.exe\r\n -V:3.12          C:\\Users\\a b\\Python312\\python.exe\r\n");

        Assert.Equal(new[] { @"C:\Python313\python.exe", @"C:\Users\a b\Python312\python.exe" }, paths);
    }

    [Fact]
    public async Task Install_fails_when_nothing_is_detected()
    {
        var executor = Executor(new FakeScripts(), new FakeDetector());

        var result = await executor.ExecuteAsync(Task(TaskActions.InstallSoftware, SoftwareCatalog.Git, "1.0", VersionRules.Latest), default);

        Assert.Equal(TaskStates.Failed, result.Status);
    }

    [Fact]
    public async Task Env_file_is_written_into_the_repository_and_keeps_other_entries()
    {
        var root = Path.Combine(Path.GetTempPath(), $"doa-{Guid.NewGuid():N}");
        var repository = Path.Combine(root, "shop", "web");
        Directory.CreateDirectory(Path.Combine(repository, ".git"));
        try
        {
            var envPath = Path.Combine(repository, ".env");
            File.WriteAllLines(envPath, new[] { "# local", "PORT=1", "KEEP=yes", "PORT=2" });
            var task = Task(TaskActions.WriteEnvFile, project: "shop", repository: "web") with
            {
                EnvironmentVariables = new() { new("PORT", "3000"), new("GREETING", "hello world") }
            };

            var executor = Executor(new FakeScripts(), new FakeDetector(), workspace: root);
            var conflict = await executor.ExecuteAsync(task, default);
            Assert.Equal(EnvConflict.ExitCode, conflict.ExitCode);
            Assert.Contains("PORT=1", File.ReadAllLines(envPath));

            var result = await executor.ExecuteAsync(task with { OverwriteLocalValues = true }, default);

            Assert.Equal(TaskStates.Completed, result.Status);
            Assert.Equal(new[] { "# local", "PORT=3000", "KEEP=yes", "GREETING='hello world'" }, File.ReadAllLines(envPath));
            Assert.DoesNotContain("hello world", result.Output);
            Assert.Contains("/.env", File.ReadAllLines(Path.Combine(repository, ".git", "info", "exclude")));

            var manifest = Path.Combine(root, ".agent", "env-test.bin");
            EnvFile.Write(repository, [new EnvVariable("TOKEN", "it's C:\\temp")], manifest, overwrite: true);
            Assert.Contains("TOKEN=\"it's C:\\temp\"", File.ReadAllLines(envPath));

            File.WriteAllLines(envPath, ["KEY=\"line1", "NAME=keep", "line2\"", "PORT=1"]);
            EnvFile.Write(repository, [new EnvVariable("KEY", "replaced")], manifest, overwrite: true);
            Assert.Equal(["KEY=replaced", "PORT=1"], File.ReadAllLines(envPath));

            EnvFile.Write(repository, [new EnvVariable("KEEP", "agent")], manifest, overwrite: true);
            File.WriteAllLines(envPath, ["KEEP=local"]);
            EnvFile.Write(repository, [], manifest, overwrite: true);
            Assert.Equal(["KEEP=local"], File.ReadAllLines(envPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Env_file_needs_valid_variables_and_an_existing_repository()
    {
        var root = Path.Combine(Path.GetTempPath(), $"doa-{Guid.NewGuid():N}");
        try
        {
            var executor = Executor(new FakeScripts(), new FakeDetector(), workspace: root);
            var task = Task(TaskActions.WriteEnvFile, project: "shop", repository: "web") with
            {
                EnvironmentVariables = new() { new("PORT", "3000") }
            };

            Assert.NotNull(TaskValidator.Validate(task with { ProjectFolder = ".." }));
            Assert.NotNull(TaskValidator.Validate(task with { EnvironmentVariables = new() { new("PORT", "1\nX=2") } }));
            Assert.NotNull(TaskValidator.Validate(task with { EnvironmentVariables = new() }));
            Assert.Equal(TaskStates.Failed, (await executor.ExecuteAsync(task, default)).Status);
            Assert.False(Directory.Exists(root));

            var projectOnly = await executor.ExecuteAsync(task with { RepositoryFolder = null }, default);
            Assert.Equal(TaskStates.Completed, projectOnly.Status);
            Assert.Equal(new[] { "PORT=3000" }, File.ReadAllLines(Path.Combine(root, "shop", ".env")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Env_file_updates_and_removes_only_the_values_the_agent_wrote()
    {
        var root = Path.Combine(Path.GetTempPath(), $"doa-{Guid.NewGuid():N}");
        try
        {
            var executor = Executor(new FakeScripts(), new FakeDetector(), workspace: root);
            var task = Task(TaskActions.WriteEnvFile, project: "shop") with
            {
                EnvironmentVariables = new() { new("A", "1"), new("B", "it's \"quoted\"") }
            };
            var envPath = Path.Combine(root, "shop", ".env");
            Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(task, default)).Status);
            File.AppendAllLines(envPath, new[] { "MINE=yes" });

            var updated = task with { EnvironmentVariables = new() { new("B", "2") } };
            Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(updated, default)).Status);
            Assert.Equal(new[] { "B=2", "MINE=yes" }, File.ReadAllLines(envPath));

            File.WriteAllLines(envPath, new[] { "B=local", "MINE=yes" });
            Assert.Equal(EnvConflict.ExitCode, (await executor.ExecuteAsync(updated, default)).ExitCode);

            File.WriteAllLines(envPath, new[] { "B=2", "MINE=yes" });
            var cleanup = task with { EnvironmentVariables = new(), RemoveManagedVariables = true };
            Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(cleanup, default)).Status);
            Assert.Equal(new[] { "MINE=yes" }, File.ReadAllLines(envPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(unchecked((int)0x8A150109), "Restart Windows")]
    [InlineData(unchecked((int)0x8A15010C), "permission prompt was declined")]
    [InlineData(unchecked((int)0x8A150105), "disk space")]
    public async Task Installer_exit_codes_are_explained(int code, string expected)
    {
        var result = await Executor(new FakeScripts { ExitCode = code }, new FakeDetector())
            .ExecuteAsync(Task(TaskActions.InstallSoftware, SoftwareCatalog.Git, "1.0", VersionRules.Latest), default);

        Assert.Equal(TaskStates.Failed, result.Status);
        Assert.Contains(expected, result.Error);
        Assert.Equal(expected == "Restart Windows", result.RestartRequired);
    }

    [Fact]
    public void Built_in_scripts_replace_an_edited_copy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"doa-{Guid.NewGuid():N}");
        try
        {
            var service = new PowerShellExecutionService(new ProcessRunner(), Options.Create(new AgentOptions { DataDirectory = root }));
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Scripts"), "*.ps1"))
            {
                var path = service.ExtractScript(Path.GetFileName(file));
                File.WriteAllText(path, "edited");
                service.ExtractScript(Path.GetFileName(file));
                Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(path));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"C:\Downloads\DevOnboardingAgentSetup (1).exe", true)]
    [InlineData(@"C:\Programs\DevOnboardingAgent.exe", false)]
    public void Only_the_downloaded_setup_installs_the_agent(string path, bool expected) =>
        Assert.Equal(expected, DeveloperOnboarding.Agent.Setup.AgentInstaller.IsSetup(path));

    [Fact]
    public async Task A_failed_preflight_check_stops_the_task()
    {
        var scripts = new FakeScripts();
        var result = await Executor(scripts, new FakeDetector(), preflight: new FailingPreflight())
            .ExecuteAsync(Task(TaskActions.InstallSoftware, SoftwareCatalog.Git, "1.0", VersionRules.Latest), default);

        Assert.Equal("Not enough disk space", result.Error);
        Assert.Empty(scripts.Calls);
    }

    [Fact]
    public async Task An_already_installed_tool_skips_preflight()
    {
        var detector = new FakeDetector();
        detector.Versions.Add("2.50.1");
        var scripts = new FakeScripts();
        var result = await Executor(scripts, detector, preflight: new FailingPreflight())
            .ExecuteAsync(Task(TaskActions.InstallSoftware, SoftwareCatalog.Git, "2.40", VersionRules.Minimum), default);

        Assert.Equal(TaskStates.Completed, result.Status);
        Assert.Empty(scripts.Calls);
    }

    [Fact]
    public async Task A_timeout_keeps_the_output_so_far()
    {
        var result = await new ProcessRunner().RunAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            new[] { "/c", "echo started & ping -n 30 127.0.0.1" }, TimeSpan.FromSeconds(2), default);

        Assert.Equal(ProcessRunner.TimedOut, result.ExitCode);
        Assert.Contains("started", result.Output);
        Assert.Contains("Timed out", result.Error);
    }

    [Fact]
    public async Task Dependencies_run_in_the_working_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"doa-{Guid.NewGuid():N}");
        var folder = Path.Combine(root, "shop", "web", "src", "app");
        Directory.CreateDirectory(folder);
        try
        {
            var scripts = new FakeScripts();
            var task = Task(TaskActions.InstallDependencies, project: "shop", repository: "web") with
            {
                DependencyType = DependencyTypes.Npm, WorkingFolder = "src/app"
            };

            Assert.Equal(TaskStates.Completed, (await Executor(scripts, new FakeDetector(), workspace: root).ExecuteAsync(task, default)).Status);
            Assert.Equal(folder, Assert.Single(scripts.Calls).Parameters["Directory"]);
            Assert.Equal(string.Empty, scripts.Calls[0].Parameters["RequiredVersion"]);
            Assert.Equal(string.Empty, scripts.Calls[0].Parameters["VersionRule"]);
            Assert.NotNull(TaskValidator.Validate(task with { WorkingFolder = "../outside" }));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData(SoftwareCatalog.Git, "Git", "2.50.1", "2.50.1")]
    [InlineData(SoftwareCatalog.Git, "GitHub CLI", "2.108.0", null)]
    [InlineData(SoftwareCatalog.Python, "Python 3.13.6 (64-bit)", "3.13.6150.0", "3.13.6")]
    [InlineData(SoftwareCatalog.DotNetSdk, "Microsoft .NET SDK 9.0.311 (x64)", "9.3.1126.6814", "9.0.311")]
    [InlineData(SoftwareCatalog.VsCode, "Microsoft Visual Studio Code (User)", "1.151.1", "1.151.1")]
    [InlineData(SoftwareCatalog.VisualStudio, "Visual Studio Community 2022", "17.14.27 (February 2026)", "17.14.27")]
    [InlineData(SoftwareCatalog.VisualStudio, "Visual Studio Build Tools 2019", "16.11.49", null)]
    [InlineData(SoftwareCatalog.Postman, "Postman x64 12.41.7", "12.41.7", "12.41.7")]
    [InlineData(SoftwareCatalog.IntelliJ, "IntelliJ IDEA 2026.3.2", "263.1234.5", "2026.3.2")]
    [InlineData(SoftwareCatalog.Java, "Eclipse Temurin JDK with Hotspot 21.0.5+11 (x64)", "21.0.5.11", "21.0.5")]
    [InlineData(SoftwareCatalog.Go, "Go Programming Language amd64 go1.27.5", "1.27.5", "1.27.5")]
    public void Installed_apps_are_read_from_the_registry(string key, string name, string version, string? expected)
    {
        Assert.Equal(expected, InstalledApps.FromRegistryEntry(key, name, version));
    }

    [Fact]
    public async Task Offboarding_removes_only_the_values_the_agent_wrote()
    {
        var root = Path.Combine(Path.GetTempPath(), $"doa-{Guid.NewGuid():N}");
        try
        {
            var executor = Executor(new FakeScripts(), new FakeDetector(), workspace: root);
            var task = Task(TaskActions.WriteEnvFile, project: "shop") with { EnvironmentVariables = new() { new("API_KEY", "1") } };
            Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(task, default)).Status);
            var envPath = Path.Combine(root, "shop", ".env");
            File.WriteAllLines(envPath, new[] { "API_KEY=edited", "MINE=yes" });

            var result = executor.CleanUp(new[] { new CleanupFolder("shop", null), new CleanupFolder("missing", "web") });

            Assert.Equal(new CleanupResult(true, 1, null), result);
            Assert.Equal(new[] { "MINE=yes" }, File.ReadAllLines(envPath));
            Assert.False(executor.CleanUp(new[] { new CleanupFolder("..", null) }).Succeeded);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Git_setup_tasks_need_valid_input_and_run_their_scripts()
    {
        var identity = Task(TaskActions.SetGitIdentity) with { GitName = "Asha Rao", GitEmail = "asha@company.test" };
        Assert.NotNull(TaskValidator.Validate(identity with { GitName = "--unset" }));
        Assert.NotNull(TaskValidator.Validate(identity with { GitEmail = "not an email" }));
        Assert.NotNull(TaskValidator.Validate(Task(TaskActions.CheckRepositoryAccess, url: "file:///c:/x", branch: "main")));

        var scripts = new FakeScripts();
        var executor = Executor(scripts, new FakeDetector());
        Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(identity, default)).Status);
        Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(identity with { ActionType = TaskActions.CreateSshKey }, default)).Status);
        Assert.Equal(TaskStates.Completed, (await executor.ExecuteAsync(
            Task(TaskActions.CheckRepositoryAccess, url: "git@github.com:a/b.git", branch: "main"), default)).Status);
        Assert.Equal(new[] { AgentScript.SetGitIdentity, AgentScript.NewSshKey, AgentScript.TestRepositoryAccess },
            scripts.Calls.Select(call => call.Script));
    }

    [Theory]
    [InlineData(SoftwareCatalog.Java, "javac 1.8.0_392", "8.0")]
    [InlineData(SoftwareCatalog.Go, "go version go1.27.5 windows/amd64", "1.27.5")]
    public void New_tool_versions_are_read(string key, string output, string expected) =>
        Assert.Equal(new[] { expected }, VersionDetector.Parse(SoftwareCatalog.FindSoftware(key)!, output));

    private sealed class FailingPreflight : IPreflight
    {
        public Task<string?> CheckAsync(AgentTask task, CancellationToken cancellationToken) =>
            System.Threading.Tasks.Task.FromResult<string?>("Not enough disk space");
    }

    private static AutomationExecutor Executor(FakeScripts scripts, FakeDetector detector, bool dryRun = false, string? workspace = null,
        IPreflight? preflight = null) =>
        new(scripts, detector, new EnvironmentScanner(detector), Options.Create(new AgentOptions
        {
            DryRun = dryRun,
            WorkspaceRoot = workspace,
            DataDirectory = workspace is null ? null : Path.Combine(workspace, ".agent")
        }), NullLogger<AutomationExecutor>.Instance, preflight);

    private sealed class FakeScripts : IScriptRunner
    {
        public List<(AgentScript Script, IReadOnlyDictionary<string, string> Parameters)> Calls { get; } = new();
        public Action? OnRun { get; init; }
        public int ExitCode { get; init; }

        public Task<ProcessResult> RunAsync(AgentScript script, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
        {
            Calls.Add((script, parameters));
            OnRun?.Invoke();
            return System.Threading.Tasks.Task.FromResult(new ProcessResult(ExitCode, "done", string.Empty));
        }
    }

    private sealed class FakeDetector : IVersionDetector
    {
        public List<string> Versions { get; } = new();

        public Task<IReadOnlyList<string>> DetectAsync(SoftwareDefinition software, CancellationToken cancellationToken) =>
            System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>(Versions.ToList());
    }
}
