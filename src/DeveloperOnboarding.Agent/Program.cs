using System.Security.Cryptography;
using System.Text;
using DeveloperOnboarding.Agent;
using DeveloperOnboarding.Agent.Communication;
using DeveloperOnboarding.Agent.Execution;
using DeveloperOnboarding.Agent.Registration;
using DeveloperOnboarding.Agent.Scanning;
using DeveloperOnboarding.Agent.Setup;
using Microsoft.Extensions.Options;

// Usage: DeveloperOnboarding.Agent [--pair CODE [--replace]] [--unpair]
// The installed agent also accepts --background, --connect and --uninstall.
var background = args.Contains("--background");
var connect = args.Contains("--connect");
if (background)
{
    SetupFlow.HideConsole();
}

// Settings are read from the agent's own folder, not from whatever folder it was started in.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args.Where(arg => !SetupFlow.Flags.Contains(arg)).ToArray(),
    ContentRootPath = AppContext.BaseDirectory
});

if (AgentInstaller.IsSetup(Environment.ProcessPath) || args.Contains("--install"))
{
    return RunSetupMode(args, builder.Configuration);
}

if (background)
{
    ConfigureBackgroundLogging(builder);
}

RegisterServices(builder);
var host = builder.Build();
var logger = host.Services.GetRequiredService<ILogger<Program>>();
var options = host.Services.GetRequiredService<IOptions<AgentOptions>>().Value;
var store = host.Services.GetRequiredService<DeviceCredentialStore>();

if (!AgentOptions.IsSecureServerUrl(options.ServerUrl))
{
    logger.LogError("Agent:ServerUrl must use HTTPS (plain HTTP is allowed only for localhost): {Url}", options.ServerUrl);
    return 1;
}

if (args.Contains("--uninstall"))
{
    return RunUninstall(store, host.Services.GetRequiredService<ResultReporter>());
}

var stoppedForConnect = false;
if (connect)
{
    if (!TryStopForConnect())
    {
        return 1;
    }

    stoppedForConnect = true;
}

// Two copies sharing one device key would run tasks side by side.
var dataId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(options.ResolvedDataDirectory).ToUpperInvariant())));
using var instance = new Mutex(initiallyOwned: true, $@"Local\DevOnboardingAgent-{dataId[..16]}", out var isOnlyInstance);
if (!isOnlyInstance)
{
    logger.LogError("The agent is already running. Stop it first.");
    RestartIfStopped(stoppedForConnect, store, options);
    return 1;
}

if (args.Contains("--unpair"))
{
    return RunUnpairMode(store, host.Services.GetRequiredService<ResultReporter>(), logger);
}

var pairingExit = await PairIfNeededAsync(host, builder, logger, options, store, connect, background, args);
if (pairingExit is not null)
{
    RestartIfStopped(stoppedForConnect, store, options);
    return pairingExit.Value;
}

if (connect)
{
    return RunConnectMode(instance);
}

await host.RunAsync();
return 0;

static int RunSetupMode(string[] arguments, IConfiguration configuration) =>
    SetupFlow.RunSetup(SetupServerUrl(arguments, configuration));

static void ConfigureBackgroundLogging(HostApplicationBuilder builder)
{
    var dataDirectory = new AgentOptions { DataDirectory = builder.Configuration["Agent:DataDirectory"] }.ResolvedDataDirectory;
    builder.Logging.ClearProviders();
    builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(dataDirectory, "agent.log")));
}

static void RegisterServices(HostApplicationBuilder builder)
{
    builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection("Agent"));
    builder.Services.AddHttpClient<BackendClient>((services, client) =>
        {
            client.BaseAddress = new Uri(services.GetRequiredService<IOptions<AgentOptions>>().Value.ServerUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(30);
        })
        // A redirect would forward the device key headers to another address.
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

    builder.Services.AddSingleton<DeviceCredentialStore>();
    builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
    builder.Services.AddSingleton<IScriptRunner, PowerShellExecutionService>();
    builder.Services.AddSingleton<IVersionDetector, VersionDetector>();
    builder.Services.AddSingleton<EnvironmentScanner>();
    builder.Services.AddSingleton<IPreflight, Preflight>();
    builder.Services.AddSingleton<AutomationExecutor>();
    builder.Services.AddSingleton<ResultReporter>();
    builder.Services.AddSingleton<AgentRegistrationService>();
    builder.Services.AddHostedService<Worker>();
}

static int RunUnpairMode(DeviceCredentialStore store, ResultReporter reporter, ILogger logger)
{
    store.Delete();
    reporter.Clear();
    logger.LogInformation("Stored device credentials were removed.");
    return 0;
}

static int RunConnectMode(Mutex instance)
{
    // The background copy needs the instance lock this process holds.
    instance.Dispose();
    AgentInstaller.StartInBackground();
    Console.WriteLine("The agent is running in the background. You can return to the dashboard.");
    SetupFlow.Pause();
    return 0;
}

static string SetupServerUrl(string[] arguments, IConfiguration configuration)
{
    // Setup often runs from Downloads, so a stray appsettings.json there must not choose the server.
    return CommandLineServer(arguments)
        ?? AgentInstaller.BuiltInServerUrl
        ?? configuration["Agent:ServerUrl"]
        ?? new AgentOptions().ServerUrl;
}

static string? CommandLineServer(string[] arguments)
{
    for (var index = 0; index < arguments.Length; index++)
    {
        if (arguments[index] is "--server" or "-server" && index + 1 < arguments.Length)
        {
            return arguments[index + 1];
        }

        if (arguments[index].StartsWith("--server=", StringComparison.OrdinalIgnoreCase))
        {
            return arguments[index]["--server=".Length..];
        }
    }

    return null;
}

static int RunUninstall(DeviceCredentialStore store, ResultReporter reporter)
{
    Console.Write("Remove the Developer Onboarding Agent from this computer? [y/N] ");
    if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
    {
        return 1;
    }

    try
    {
        store.Delete();
        reporter.Clear();
        AgentInstaller.Uninstall();
        return 0;
    }
    catch (InvalidOperationException ex)
    {
        Console.WriteLine(ex.Message);
        return 1;
    }
}

static bool TryStopForConnect()
{
    try
    {
        AgentInstaller.StopRunning();
        return true;
    }
    catch (InvalidOperationException ex)
    {
        Console.WriteLine(ex.Message);
        SetupFlow.Pause();
        return false;
    }
}

static void RestartIfStopped(bool stopped, DeviceCredentialStore store, AgentOptions options)
{
    var credential = store.Load();
    if (stopped && credential is not null && credential.ServerUrl == options.ServerUrl)
    {
        AgentInstaller.StartInBackground();
    }
}

static async Task<int?> PairIfNeededAsync(IHost host, HostApplicationBuilder builder, ILogger logger, AgentOptions options,
    DeviceCredentialStore store, bool connect, bool background, string[] arguments)
{
    var credential = store.Load();
    var pairingCode = builder.Configuration["pair"];
    if (connect && pairingCode is null && credential?.ServerUrl == options.ServerUrl)
    {
        Console.Write("This computer is already paired. Enter a new pairing code to pair it again, or press Enter to start the agent: ");
        pairingCode = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(pairingCode))
        {
            pairingCode = null;
        }
    }

    if (pairingCode is null && (credential is null || credential.ServerUrl != options.ServerUrl))
    {
        if (background || Console.IsInputRedirected)
        {
            logger.LogError("This computer is not paired. Run the agent with --pair CODE.");
            return 1;
        }

        Console.Write("Enter the pairing code shown in the dashboard: ");
        pairingCode = Console.ReadLine();
    }

    if (!string.IsNullOrWhiteSpace(pairingCode))
    {
        try
        {
            var registration = host.Services.GetRequiredService<AgentRegistrationService>();
            try
            {
                await registration.PairAsync(pairingCode, CancellationToken.None, arguments.Contains("--replace"));
            }
            catch (BackendException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                if (Console.IsInputRedirected)
                {
                    logger.LogError("{Message} Run the agent again with --pair CODE --replace to replace the old pairing.", ex.Message);
                    return 1;
                }

                Console.Write($"{ex.Message} Replace the old pairing and skip its open tasks? [y/N] ");
                if (!string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase))
                {
                    logger.LogInformation("Pairing cancelled.");
                    return 1;
                }

                await registration.PairAsync(pairingCode, CancellationToken.None, replaceExisting: true);
            }

            host.Services.GetRequiredService<ResultReporter>().Clear();
            logger.LogInformation("Paired with {Url}", options.ServerUrl);
        }
        catch (Exception ex) when (ex is BackendException or HttpRequestException or TaskCanceledException)
        {
            logger.LogError("Pairing failed: {Message}", ex.Message);
            if (connect)
            {
                SetupFlow.Pause();
            }

            return 1;
        }
    }
    else if (credential is null || credential.ServerUrl != options.ServerUrl)
    {
        logger.LogError("No pairing code was entered.");
        return 1;
    }

    return null;
}
