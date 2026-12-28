namespace DeveloperOnboarding.Api.Security;

public class AccountOptions
{
    /// <summary>Self-registered developers confirm their email address before signing in.</summary>
    public bool RequireEmailVerification { get; set; } = true;

    /// <summary>Passwords chosen by an administrator must be replaced at the next sign-in.</summary>
    public bool RequirePasswordChange { get; set; } = true;
}
