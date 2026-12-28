using System.ComponentModel.DataAnnotations;
using DeveloperOnboarding.Api.Common;

namespace DeveloperOnboarding.Api.DTOs;

public record TemplateRequirementDto(string Category, string SoftwareKey, string SoftwareName, string RequiredVersion,
    string VersionRule, string ApprovedSource);

public record SetupTemplateDto(int SetupTemplateId, string Name, string Description, List<TemplateRequirementDto> Requirements,
    int Revision, DateTime CreatedAt);

public class SaveTemplateRequest
{
    [Required(ErrorMessage = "Enter a template name."), SingleLine(ErrorMessage = "Template name cannot contain line breaks or control characters."),
     MeaningfulText(ErrorMessage = "Template name must include at least one letter or number."),
     StringLength(100, ErrorMessage = "Template name can be at most 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Description can be at most 500 characters.")]
    public string? Description { get; set; }

    /// <summary>Copies this project's requirements instead of using Requirements.</summary>
    public int? FromProjectId { get; set; }

    [MaxLength(50, ErrorMessage = "A template can hold at most 50 requirements.")]
    public List<SaveRequirementRequest> Requirements { get; set; } = new();

    public int? Revision { get; set; }
}

public record ApplyTemplateResult(int Added, List<string> Skipped);
