using System.Security.Cryptography;
using DeveloperOnboarding.Api.Common;

namespace DeveloperOnboarding.Api.Security;

/// <summary>Applied wherever a password is set: registration, admin screens, password change and first-run seeding.</summary>
public static class PasswordPolicy
{
    public const string Requirement =
        "Password must be at least 8 characters and contain an upper-case letter, a lower-case letter, a number and a symbol.";

    public static bool IsStrong(string? password) =>
        password is { Length: >= 8 and <= 100 }
        && password.Any(char.IsUpper)
        && password.Any(char.IsLower)
        && password.Any(char.IsDigit)
        && password.Any(character => !char.IsLetterOrDigit(character));

    public static void Ensure(string password, string field = "password")
    {
        if (!IsStrong(password))
        {
            throw AppException.Invalid(field, Requirement);
        }
    }

    /// <summary>A password nobody is told, used until an invited developer chooses their own.</summary>
    public static string UnusablePassword()
    {
        var password = $"Aa1#{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}";
        Ensure(password);
        return password;
    }
}

/// <summary>
/// Self-registration is limited to the domains in Registration:AllowedEmailDomains and is off when the list
/// is empty. Accounts created by an admin are not restricted.
/// </summary>
public class RegistrationPolicy
{
    private readonly string[] _domains;

    public RegistrationPolicy(IConfiguration configuration)
    {
        _domains = (configuration.GetSection("Registration:AllowedEmailDomains").Get<string[]>() ?? Array.Empty<string>())
            .Select(domain => domain.Trim().TrimStart('@').ToLowerInvariant())
            .Where(domain => domain.Length > 0)
            .ToArray();
    }

    public IReadOnlyList<string> AllowedDomains => _domains;

    public void Ensure(string email)
    {
        if (_domains.Length == 0)
        {
            throw AppException.Forbidden("Self-registration is disabled. Ask your administrator to create your account.");
        }

        var domain = email.Trim().ToLowerInvariant().Split('@').Last();
        if (!_domains.Contains(domain))
        {
            throw AppException.Invalid("email", $"Use your company email address ({string.Join(", ", _domains.Select(item => "@" + item))}).");
        }
    }
}
