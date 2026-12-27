using System.ComponentModel.DataAnnotations;

namespace DeveloperOnboarding.Api.DTOs;

public class LoginRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string Password { get; set; } = string.Empty;
}

public class RegisterRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 8)]
    public string Password { get; set; } = string.Empty;

    [StringLength(150)]
    public string? FullName { get; set; }
}

public class ChangePasswordRequest
{
    [Required, StringLength(100)]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required, StringLength(100, MinimumLength = 8)]
    public string NewPassword { get; set; } = string.Empty;
}

public record AuthResponse(string Token, string Email, string Role, int UserId, int? DeveloperId);

public record CurrentUserResponse(string Email, string Role, int UserId, int? DeveloperId, bool IsActive);
