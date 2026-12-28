using System.ComponentModel.DataAnnotations;

namespace DeveloperOnboarding.Api.DTOs;

public record ProjectRef(int ProjectId, string Name);

public record DeveloperDto(
    int DeveloperId,
    string Email,
    string FullName,
    string EmployeeCode,
    string OnboardingStatus,
    bool IsActive,
    int ConnectedDevices,
    int DeviceCount,
    int CompletedTasks,
    int TotalTasks,
    List<ProjectRef> Projects);

public class CreateDeveloperRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 8)]
    public string Password { get; set; } = string.Empty;

    [StringLength(150)]
    public string? FullName { get; set; }

    [StringLength(30)]
    public string? EmployeeCode { get; set; }

    public List<int> ProjectIds { get; set; } = new();
}

public class UpdateDeveloperRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [StringLength(150)]
    public string? FullName { get; set; }

    [Required, StringLength(30)]
    public string EmployeeCode { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>Optional. Leave empty to keep the current password.</summary>
    [StringLength(100, MinimumLength = 8)]
    public string? NewPassword { get; set; }
}

public record ProjectDto(int ProjectId, string Name, string Description, string Instructions, int DeveloperCount, int RequirementCount, int RepositoryCount);

public record RepositoryDto(int RepositoryId, int ProjectId, string Name, string Url, string Branch, string DependencyType);

public record RequirementDto(int RequirementId, int ProjectId, string Category, string SoftwareKey, string SoftwareName, string RequiredVersion, string VersionRule, string ApprovedSource);

public record ProjectDetailDto(
    int ProjectId,
    string Name,
    string Description,
    string Instructions,
    List<RepositoryDto> Repositories,
    List<RequirementDto> Requirements,
    List<AssignedDeveloperDto> Developers,
    List<EnvironmentVariableDto> EnvironmentVariables);

/// <param name="Value">Only returned to administrators.</param>
public record EnvironmentVariableDto(int EnvironmentVariableId, int ProjectId, string Name, string? Value);

public class SaveEnvironmentVariableRequest
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(2000)]
    public string Value { get; set; } = string.Empty;
}

public record AssignedDeveloperDto(int DeveloperId, string FullName, string Email, string OnboardingStatus, DateTime AssignedOn);

public class SaveProjectRequest
{
    [Required, StringLength(150)]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000)]
    public string? Description { get; set; }

    [StringLength(4000)]
    public string? Instructions { get; set; }
}

public class SaveRepositoryRequest
{
    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(500)]
    public string Url { get; set; } = string.Empty;

    [StringLength(100)]
    public string? Branch { get; set; }

    [StringLength(20)]
    public string? DependencyType { get; set; }
}

public class SaveRequirementRequest
{
    [StringLength(20)]
    public string? Category { get; set; }

    [Required, StringLength(50)]
    public string SoftwareKey { get; set; } = string.Empty;

    [StringLength(30)]
    public string? RequiredVersion { get; set; }

    [StringLength(20)]
    public string? VersionRule { get; set; }

    [StringLength(200)]
    public string? ApprovedSource { get; set; }
}
