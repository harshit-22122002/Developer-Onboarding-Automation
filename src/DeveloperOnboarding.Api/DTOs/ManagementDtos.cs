using System.ComponentModel.DataAnnotations;
using DeveloperOnboarding.Api.Common;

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
    List<ProjectRef> Projects,
    int Revision = 0,
    List<string>? Warnings = null,
    DeveloperProfileDto? Profile = null,
    string AccountState = AccountStates.Ready);

public static class AccountStates
{
    public const string Ready = "Ready";
    public const string Invited = "Invited";
    public const string Unverified = "Unverified";
    public const string TemporaryPassword = "TemporaryPassword";
}

public record DeveloperProfileDto(
    string PhoneNumber,
    string JobTitle,
    string Department,
    string Team,
    string Location,
    string EmploymentType,
    DateOnly? StartDate,
    string ManagerName,
    string ManagerEmail);

/// <summary>Employment details. On update, a field left out (null) keeps its value and an empty string clears it.</summary>
public abstract class DeveloperProfileRequest
{
    public static readonly string[] EmploymentTypes = ["Full-time", "Part-time", "Contract", "Intern"];

    [SingleLine, StringLength(20, ErrorMessage = "Phone number can be at most 20 characters.")]
    public string? PhoneNumber { get; set; }

    [SingleLine, MeaningfulText, StringLength(100, ErrorMessage = "Job title can be at most 100 characters.")]
    public string? JobTitle { get; set; }

    [SingleLine, MeaningfulText, StringLength(100, ErrorMessage = "Department can be at most 100 characters.")]
    public string? Department { get; set; }

    [SingleLine, MeaningfulText, StringLength(100, ErrorMessage = "Team can be at most 100 characters.")]
    public string? Team { get; set; }

    [SingleLine, MeaningfulText, StringLength(100, ErrorMessage = "Location can be at most 100 characters.")]
    public string? Location { get; set; }

    [StringLength(20, ErrorMessage = "Choose an employment type.")]
    public string? EmploymentType { get; set; }

    /// <summary>A date in yyyy-MM-dd format.</summary>
    [StringLength(10, ErrorMessage = "Enter a valid start date.")]
    public string? StartDate { get; set; }

    [SingleLine, PersonName, StringLength(150, ErrorMessage = "Manager name can be at most 150 characters.")]
    public string? ManagerName { get; set; }

    [ValidEmail, StringLength(256, ErrorMessage = FieldMessages.EmailLength)]
    public string? ManagerEmail { get; set; }
}

internal static class FieldMessages
{
    public const string EmailRequired = "Enter an email address.";
    public const string EmailLength = "Email can be at most 256 characters.";
    public const string PasswordLength = "Password must be 8 to 100 characters.";
    public const string FullNameLength = "Full name can be at most 150 characters.";
    public const string CodePattern = @"^[A-Za-z0-9][A-Za-z0-9_-]*$";
    public const string CodeInvalid = "Employee code can contain only letters, numbers, hyphens and underscores.";
    public const string CodeLength = "Employee code can be at most 30 characters.";
}

public class CreateDeveloperRequest : DeveloperProfileRequest
{
    [Required(ErrorMessage = FieldMessages.EmailRequired), ValidEmail, StringLength(256, ErrorMessage = FieldMessages.EmailLength)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Required unless an invitation is sent.</summary>
    [StringLength(100, MinimumLength = 8, ErrorMessage = FieldMessages.PasswordLength)]
    public string? Password { get; set; }

    /// <summary>Emails the developer a link to choose their own password.</summary>
    public bool SendInvitation { get; set; }

    [Required(ErrorMessage = "Enter the developer's full name."), SingleLine, PersonName, StringLength(150, ErrorMessage = FieldMessages.FullNameLength)]
    public string? FullName { get; set; }

    [StringLength(30, ErrorMessage = FieldMessages.CodeLength)]
    [RegularExpression(FieldMessages.CodePattern, ErrorMessage = FieldMessages.CodeInvalid)]
    public string? EmployeeCode { get; set; }

    [MaxLength(100, ErrorMessage = "Assign at most 100 projects at once.")]
    public List<int> ProjectIds { get; set; } = new();
}

public class UpdateDeveloperRequest : DeveloperProfileRequest
{
    [Required(ErrorMessage = FieldMessages.EmailRequired), ValidEmail, StringLength(256, ErrorMessage = FieldMessages.EmailLength)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Leave out to keep the current name.</summary>
    [SingleLine, PersonName, StringLength(150, ErrorMessage = FieldMessages.FullNameLength)]
    public string? FullName { get; set; }

    [Required(ErrorMessage = "Enter an employee code."), StringLength(30, ErrorMessage = FieldMessages.CodeLength)]
    [RegularExpression(FieldMessages.CodePattern, ErrorMessage = FieldMessages.CodeInvalid)]
    public string EmployeeCode { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    /// <summary>Optional. Leave empty to keep the current password.</summary>
    [StringLength(100, MinimumLength = 8, ErrorMessage = FieldMessages.PasswordLength)]
    public string? NewPassword { get; set; }

    public int? Revision { get; set; }
}

public record ProjectDto(int ProjectId, string Name, string Description, string Instructions, int DeveloperCount, int RequirementCount, int RepositoryCount);

public record RepositoryDto(int RepositoryId, int ProjectId, string Name, string Url, string Branch, string DependencyType,
    string WorkingFolder = "", int Revision = 0, bool IsPrivate = false);

public record RequirementDto(int RequirementId, int ProjectId, string Category, string SoftwareKey, string SoftwareName, string RequiredVersion, string VersionRule, string ApprovedSource,
    int Revision = 0, List<string>? Warnings = null);

public record ProjectDetailDto(
    int ProjectId,
    string Name,
    string Description,
    string Instructions,
    List<RepositoryDto> Repositories,
    List<RequirementDto> Requirements,
    List<AssignedDeveloperDto> Developers,
    List<EnvironmentVariableDto> EnvironmentVariables,
    int Revision = 0,
    string FolderName = "",
    List<string>? Warnings = null);

/// <param name="Value">Only returned to administrators after saving or revealing it.</param>
/// <param name="Unreadable">True when the stored value can no longer be decrypted.</param>
public record EnvironmentVariableDto(int EnvironmentVariableId, int ProjectId, string Name, string? Value, int Revision = 0,
    bool Unreadable = false);

public class SaveEnvironmentVariableRequest
{
    [Required(ErrorMessage = "Enter a variable name."), StringLength(100, ErrorMessage = "Variable name can be at most 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a value."), StringLength(2000, ErrorMessage = "Value can be at most 2000 characters.")]
    public string Value { get; set; } = string.Empty;

    public int? Revision { get; set; }
}

public class ImportEnvironmentVariablesRequest
{
    [Required(ErrorMessage = "Paste at least one NAME=value line."), MinLength(1, ErrorMessage = "Paste at least one NAME=value line."), MaxLength(100, ErrorMessage = "Import at most 100 variables at once.")]
    public List<SaveEnvironmentVariableRequest> Variables { get; set; } = new();
}

public record AssignedDeveloperDto(int DeveloperId, string FullName, string Email, string OnboardingStatus, DateTime AssignedOn);

public class SaveProjectRequest
{
    [Required(ErrorMessage = "Enter a project name."), SingleLine(ErrorMessage = "Project name cannot contain line breaks or control characters."), MeaningfulText(ErrorMessage = "Project name must include at least one letter or number."), StringLength(150, ErrorMessage = "Project name can be at most 150 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(1000, ErrorMessage = "Description can be at most 1000 characters.")]
    public string? Description { get; set; }

    [StringLength(4000, ErrorMessage = "Instructions can be at most 4000 characters.")]
    public string? Instructions { get; set; }

    /// <summary>Used only when creating a project: its requirements are copied from this template.</summary>
    public int? TemplateId { get; set; }

    public int? Revision { get; set; }
}

public class SaveRepositoryRequest
{
    [Required(ErrorMessage = "Enter a repository name."), SingleLine(ErrorMessage = "Repository name cannot contain line breaks or control characters."), MeaningfulText(ErrorMessage = "Repository name must include at least one letter or number."), StringLength(100, ErrorMessage = "Repository name can be at most 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the repository URL."), StringLength(500, ErrorMessage = "Repository URL can be at most 500 characters.")]
    public string Url { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Branch can be at most 100 characters.")]
    public string? Branch { get; set; }

    [StringLength(20, ErrorMessage = "Choose a dependency type from the list.")]
    public string? DependencyType { get; set; }

    [StringLength(200, ErrorMessage = "Working folder can be at most 200 characters.")]
    public string? WorkingFolder { get; set; }

    public bool IsPrivate { get; set; }

    public int? Revision { get; set; }
}

public class SaveRequirementRequest
{
    [StringLength(20, ErrorMessage = "Category must be Software or Setting.")]
    public string? Category { get; set; }

    [Required(ErrorMessage = "Choose a requirement."), StringLength(50, ErrorMessage = "Choose a requirement from the approved list.")]
    public string SoftwareKey { get; set; } = string.Empty;

    [StringLength(30, ErrorMessage = "Version can be at most 30 characters.")]
    public string? RequiredVersion { get; set; }

    [StringLength(20, ErrorMessage = "Version rule must be Minimum, Exact or Latest.")]
    public string? VersionRule { get; set; }

    [SingleLine, StringLength(200, ErrorMessage = "Approved source can be at most 200 characters.")]
    public string? ApprovedSource { get; set; }

    public int? Revision { get; set; }
}
