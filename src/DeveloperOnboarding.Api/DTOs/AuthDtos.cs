using System.ComponentModel.DataAnnotations;

namespace DeveloperOnboarding.Api.DTOs;

public class LoginRequest
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required, MinLength(8)]
    public string Password { get; set; } = string.Empty;
}

public class RegisterRequest
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required, MinLength(8)]
    public string Password { get; set; } = string.Empty;

    public string? EmployeeCode { get; set; }
}

public record AuthResponse(string Token, string Email, string Role, int UserId, int? DeveloperId);

public record CurrentUserResponse(string Email, string Role, int UserId, int? DeveloperId, bool IsActive);

public record DeveloperDto(int DeveloperId, string Email, string EmployeeCode, string OnboardingStatus, bool IsActive);

public record ProjectDto(int ProjectId, string Name, string Description, string Instructions);
