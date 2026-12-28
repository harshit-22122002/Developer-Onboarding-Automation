using System.ComponentModel.DataAnnotations;
using DeveloperOnboarding.Api.Common;

namespace DeveloperOnboarding.Api.DTOs;

public class LoginRequest
{
    [Required(ErrorMessage = "Enter your email address."), ValidEmail, StringLength(256, ErrorMessage = "Email can be at most 256 characters.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter your password."), StringLength(100, ErrorMessage = "Password can be at most 100 characters.")]
    public string Password { get; set; } = string.Empty;
}

public class RegisterRequest
{
    [Required(ErrorMessage = "Enter your email address."), ValidEmail, StringLength(256, ErrorMessage = "Email can be at most 256 characters.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a password."), StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be 8 to 100 characters.")]
    public string Password { get; set; } = string.Empty;

    [SingleLine, PersonName, StringLength(150, ErrorMessage = "Full name can be at most 150 characters.")]
    public string? FullName { get; set; }
}

public class ChangePasswordRequest
{
    [Required(ErrorMessage = "Enter your current password."), StringLength(100, ErrorMessage = "Password can be at most 100 characters.")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter a new password."), StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be 8 to 100 characters.")]
    public string NewPassword { get; set; } = string.Empty;
}

public record AuthResponse(string Token, string Email, string Role, int UserId, int? DeveloperId);

public record CurrentUserResponse(string Email, string Role, int UserId, int? DeveloperId, bool IsActive);

public record RegistrationOptions(bool Enabled, List<string> AllowedDomains);
