using System.Security.Cryptography;
using System.Text;
using DeveloperOnboarding.Agent;
using DeveloperOnboarding.Agent.Communication;
using DeveloperOnboarding.Agent.Execution;
using DeveloperOnboarding.Agent.Registration;
using DeveloperOnboarding.Agent.Scanning;
using Microsoft.Extensions.Options;

// Usage: DeveloperOnboarding.Agent [--pair CODE [--replace]] [--unpair]
// Settings are read from the agent's own folder, not from whatever folder it was started in.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args.Where(arg => arg != "--replace").ToArray(),
    ContentRootPath = AppContext.BaseDirectory
});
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

var host = builder.Build();
var logger = host.Services.GetRequiredService<ILogger<Program>>();
var options = host.Services.GetRequiredService<IOptions<AgentOptions>>().Value;
var store = host.Services.GetRequiredService<DeviceCredentialStore>();

if (!AgentOptions.IsSecureServerUrl(options.ServerUrl))
{
    logger.LogError("Agent:ServerUrl must use HTTPS (plain HTTP is allowed only for localhost): {Url}", options.ServerUrl);
    return 1;
}

// Two copies sharing one device key would run tasks side by side.
var dataId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(options.ResolvedDataDirectory).ToUpperInvariant())));
using var instance = new Mutex(initiallyOwned: true, $@"Local\DevOnboardingAgent-{dataId[..16]}", out var isOnlyInstance);
if (!isOnlyInstance)
{
    logger.LogError("The agent is already running. Stop it first.");
    return 1;
}

if (args.Contains("--unpair"))
{
    store.Delete();
    host.Services.GetRequiredService<ResultReporter>().Clear();
    logger.LogInformation("Stored device credentials were removed.");
    return 0;
}

var credential = store.Load();
var pairingCode = builder.Configuration["pair"];
if (pairingCode is null && (credential is null || credential.ServerUrl != options.ServerUrl))
{
    if (Console.IsInputRedirected)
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
            await registration.PairAsync(pairingCode, CancellationToken.None, args.Contains("--replace"));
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
        // Results of the previous pairing are dropped only once the new one has worked.
        host.Services.GetRequiredService<ResultReporter>().Clear();
        logger.LogInformation("Paired with {Url}", options.ServerUrl);
    }
    catch (Exception ex) when (ex is BackendException or HttpRequestException or TaskCanceledException)
    {
        logger.LogError("Pairing failed: {Message}", ex.Message);
        return 1;
    }
}
else if (credential is null || credential.ServerUrl != options.ServerUrl)
{
    // The stored key belongs to another server and must not be sent to this one.
    logger.LogError("No pairing code was entered.");
    return 1;
}

await host.RunAsync();
return 0;
