using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Entities;

/// <summary>A reusable set of requirements that administrators apply to projects.</summary>
public class SetupTemplate
{
    public int SetupTemplateId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Revision { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public ICollection<TemplateRequirement> Requirements { get; set; } = new List<TemplateRequirement>();
}

public class TemplateRequirement
{
    public int TemplateRequirementId { get; set; }
    public int SetupTemplateId { get; set; }
    public string Category { get; set; } = ProjectRequirement.SoftwareCategory;
    public string SoftwareKey { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public string RequiredVersion { get; set; } = string.Empty;
    public string VersionRule { get; set; } = VersionRules.Minimum;
    public string ApprovedSource { get; set; } = string.Empty;
    public SetupTemplate Template { get; set; } = null!;

    public static TemplateRequirement From(ProjectRequirement requirement) => new()
    {
        Category = requirement.Category,
        SoftwareKey = requirement.SoftwareKey,
        SoftwareName = requirement.SoftwareName,
        RequiredVersion = requirement.RequiredVersion,
        VersionRule = requirement.VersionRule,
        ApprovedSource = requirement.ApprovedSource
    };

    public ProjectRequirement ToProjectRequirement(int projectId = 0) => new()
    {
        ProjectId = projectId,
        Category = Category,
        SoftwareKey = SoftwareKey,
        SoftwareName = SoftwareName,
        RequiredVersion = RequiredVersion,
        VersionRule = VersionRule,
        ApprovedSource = ApprovedSource
    };
}
