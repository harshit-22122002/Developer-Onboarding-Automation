using DeveloperOnboarding.Api.Common;

namespace DeveloperOnboarding.Api.Services;

public record AgentPackageDto(bool Available, long SizeBytes, DateTime? BuiltAt);

/// <summary>The Local Agent installer developers download from the dashboard.</summary>
public class AgentPackage
{
    public const string FileName = "DevOnboardingAgentSetup.exe";
    private readonly string _path;

    public AgentPackage(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration["AgentInstaller:Path"];
        _path = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? Path.Combine("AgentPackage", FileName) : configured,
            environment.ContentRootPath);
    }

    public AgentPackageDto Describe()
    {
        var file = new FileInfo(_path);
        return file.Exists ? new AgentPackageDto(true, file.Length, file.LastWriteTimeUtc) : new AgentPackageDto(false, 0, null);
    }

    public string RequirePath() => File.Exists(_path)
        ? _path
        : throw AppException.NotFound("The agent installer is not available. Ask your administrator for it.");
}
