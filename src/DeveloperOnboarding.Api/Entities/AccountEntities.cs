namespace DeveloperOnboarding.Api.Entities;

/// <summary>A single-use link sent by email to reset a password, verify an address or accept an invitation.</summary>
public class AccountToken
{
    public const string PasswordReset = "PasswordReset";
    public const string EmailVerification = "EmailVerification";
    public const string Invitation = "Invitation";

    public int AccountTokenId { get; set; }
    public int UserId { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>The address the link was sent to. The link stops working when the account's email changes.</summary>
    public string Email { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public User User { get; set; } = null!;

    public bool IsUsable(DateTime now) => UsedAt is null && ExpiresAt > now && User.IsActive && User.Email == Email;
}

/// <summary>A session that was signed out before its token expired.</summary>
public class RevokedSession
{
    public string SessionId { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}
