using DeveloperOnboarding.Agent.Registration;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Scanning;

public class EnvironmentScanner
{
    private readonly IVersionDetector _detector;

    public EnvironmentScanner(IVersionDetector detector)
    {
        _detector = detector;
    }

    public async Task<ScanUploadRequest> ScanAsync(CancellationToken cancellationToken) =>
        new(Environment.MachineName, AgentRegistrationService.OsDescription,
            await ScanAsync(SoftwareCatalog.Software, cancellationToken));

    /// <summary>One entry per installed version; a single entry without a version when missing.</summary>
    public async Task<List<ScannedSoftware>> ScanAsync(IEnumerable<SoftwareDefinition> software, CancellationToken cancellationToken)
    {
        var results = new List<ScannedSoftware>();
        foreach (var definition in software)
        {
            var (versions, unknown) = await _detector.ProbeAsync(definition, cancellationToken);
            if (versions.Count == 0)
            {
                results.Add(new ScannedSoftware(definition.Key, definition.Name, null, unknown));
                continue;
            }

            results.AddRange(versions.Select(version => new ScannedSoftware(definition.Key, definition.Name, version)));
        }

        return results;
    }
}
