using System.Runtime.InteropServices;
using DeveloperOnboarding.Agent.Communication;
using DeveloperOnboarding.Shared;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Registration;

public class AgentRegistrationService
{
    private readonly BackendClient _backend;
    private readonly DeviceCredentialStore _store;
    private readonly AgentOptions _options;

    public AgentRegistrationService(BackendClient backend, DeviceCredentialStore store, IOptions<AgentOptions> options)
    {
        _backend = backend;
        _store = store;
        _options = options.Value;
    }

    public static string OsDescription => $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})";

    public async Task PairAsync(string pairingCode, CancellationToken cancellationToken, bool replaceExisting = false)
    {
        var response = await _backend.RegisterAsync(
            new RegisterDeviceRequest(pairingCode.Trim(), Environment.MachineName, OsDescription, AgentOptions.Version, replaceExisting),
            cancellationToken);
        _store.Save(new DeviceCredential(_options.ServerUrl, response.DeviceId, response.DeviceKey));
    }
}
