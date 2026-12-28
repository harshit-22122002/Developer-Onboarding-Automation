using System.Security.Cryptography;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Issues and redeems the one-time links for password resets, email verification and invitations.</summary>
public class AccountLinkService
{
    private const string InvalidLink = "This link is invalid or has expired. Request a new one.";
    private static readonly TimeSpan ResendDelay = TimeSpan.FromMinutes(1);

    private readonly IRepository<AccountToken> _tokens;
    private readonly IRepository<User> _users;
    private readonly NotificationService _notifications;
    private readonly AccountOptions _options;
    private readonly ILogger<AccountLinkService> _logger;
    private readonly PasswordHasher<User> _passwordHasher = new();

    public AccountLinkService(IRepository<AccountToken> tokens, IRepository<User> users, NotificationService notifications,
        IOptions<AccountOptions> options, ILogger<AccountLinkService> logger)
    {
        _tokens = tokens;
        _users = users;
        _notifications = notifications;
        _options = options.Value;
        _logger = logger;
    }

    public bool CanSendLinks => _notifications.CanSendLinks;

    public bool VerifiesEmail => _options.RequireEmailVerification && CanSendLinks;

    public bool RequiresPasswordChange => _options.RequirePasswordChange;

    public void EnsureCanSendLinks()
    {
        if (!CanSendLinks)
        {
            throw AppException.Conflict("Email links are not available. Ask your administrator for help.");
        }
    }

    /// <summary>Queues a new link and cancels earlier ones of the same kind. The caller saves.</summary>
    public async Task IssueAsync(User user, string purpose)
    {
        EnsureCanSendLinks();
        var now = DateTime.UtcNow;
        if (user.UserId != 0)
        {
            await CancelAsync(user.UserId, purpose);
        }

        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        _tokens.Add(new AccountToken
        {
            User = user,
            Purpose = purpose,
            TokenHash = SecretHasher.Hash(token),
            Email = user.Email,
            CreatedAt = now,
            ExpiresAt = now + LifetimeOf(purpose)
        });
        _notifications.AccountLink(user, purpose, token);
    }

    /// <summary>Answers the same whether or not the account exists, so addresses cannot be discovered.</summary>
    public async Task RequestPasswordResetAsync(string email)
    {
        EnsureCanSendLinks();
        var user = await FindActiveAsync(email);
        if (user is null)
        {
            return;
        }

        var purpose = user.InvitationPending ? AccountToken.Invitation : AccountToken.PasswordReset;
        await IssueUnlessRecentAsync(user, purpose);
    }

    public async Task ResendVerificationAsync(string email)
    {
        EnsureCanSendLinks();
        var user = await FindActiveAsync(email);
        if (user is { EmailVerified: false })
        {
            await IssueUnlessRecentAsync(user, AccountToken.EmailVerification);
        }
    }

    public async Task VerifyEmailAsync(string token)
    {
        var link = await RedeemAsync(token, AccountToken.EmailVerification);
        link.User.EmailVerified = true;
        if (link.User.Developer is not null)
        {
            _notifications.RegistrationCompleted(link.User);
        }

        await _tokens.SaveAsync();
        _logger.LogInformation("Email verified for user {UserId}", link.UserId);
    }

    public Task ResetPasswordAsync(SetPasswordRequest request) => SetPasswordAsync(request, AccountToken.PasswordReset);

    public Task AcceptInvitationAsync(SetPasswordRequest request) => SetPasswordAsync(request, AccountToken.Invitation);

    public async Task ResendInvitationAsync(int developerId)
    {
        var user = await _users.Query().Include(item => item.Developer)
            .FirstOrDefaultAsync(item => item.Developer != null && item.Developer.DeveloperId == developerId)
            ?? throw AppException.NotFound("Developer was not found.");
        if (!user.IsActive || !user.InvitationPending)
        {
            throw AppException.Conflict("This developer has no pending invitation.");
        }

        if (await WasSentRecentlyAsync(user.UserId, AccountToken.Invitation))
        {
            throw AppException.TooManyRequests("An invitation was just sent. Wait a minute before sending another.");
        }

        await IssueAsync(user, AccountToken.Invitation);
        await _tokens.SaveAsync();
    }

    public async Task CancelAllAsync(int userId)
    {
        var open = await _tokens.Query().Where(item => item.UserId == userId && item.UsedAt == null).ToListAsync();
        open.ForEach(item => item.UsedAt = DateTime.UtcNow);
    }

    private async Task SetPasswordAsync(SetPasswordRequest request, string purpose)
    {
        PasswordPolicy.Ensure(request.NewPassword, "newPassword");
        var link = await RedeemAsync(request.Token, purpose);
        var user = link.User;
        user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);
        user.SessionVersion++;
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        user.MustChangePassword = false;
        user.InvitationPending = false;
        // Following the emailed link proves ownership of the address.
        user.EmailVerified = true;
        await CancelAllAsync(user.UserId);
        if (purpose == AccountToken.PasswordReset)
        {
            _notifications.PasswordChanged(user);
        }

        await _tokens.SaveAsync();
        _logger.LogInformation("Password set for user {UserId} through a {Purpose} link", user.UserId, purpose);
    }

    private async Task IssueUnlessRecentAsync(User user, string purpose)
    {
        if (await WasSentRecentlyAsync(user.UserId, purpose))
        {
            return;
        }

        await IssueAsync(user, purpose);
        await _tokens.SaveAsync();
    }

    private Task<bool> WasSentRecentlyAsync(int userId, string purpose)
    {
        var since = DateTime.UtcNow - ResendDelay;
        return _tokens.Query().AnyAsync(item => item.UserId == userId && item.Purpose == purpose && item.UsedAt == null && item.CreatedAt > since);
    }

    private async Task CancelAsync(int userId, string purpose)
    {
        var open = await _tokens.Query().Where(item => item.UserId == userId && item.Purpose == purpose && item.UsedAt == null).ToListAsync();
        open.ForEach(item => item.UsedAt = DateTime.UtcNow);
    }

    private async Task<AccountToken> RedeemAsync(string token, string purpose)
    {
        var hash = SecretHasher.Hash(token.Trim());
        var link = await _tokens.Query().Include(item => item.User).ThenInclude(user => user.Developer)
            .FirstOrDefaultAsync(item => item.TokenHash == hash && item.Purpose == purpose);
        var now = DateTime.UtcNow;
        if (link is null || !link.IsUsable(now))
        {
            throw AppException.BadRequest(InvalidLink);
        }

        link.UsedAt = now;
        return link;
    }

    private Task<User?> FindActiveAsync(string email)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return _users.Query().Include(item => item.Developer).FirstOrDefaultAsync(item => item.Email == normalized && item.IsActive);
    }

    private static TimeSpan LifetimeOf(string purpose) => purpose switch
    {
        AccountToken.PasswordReset => TimeSpan.FromMinutes(30),
        AccountToken.EmailVerification => TimeSpan.FromHours(24),
        _ => TimeSpan.FromDays(7)
    };
}
