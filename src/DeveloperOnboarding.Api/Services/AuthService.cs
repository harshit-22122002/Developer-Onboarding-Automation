using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

public class AuthService
{
    private readonly IRepository<User> _users;
    private readonly DeveloperService _developerService;
    private readonly JwtTokenService _jwtTokenService;
    private readonly ILogger<AuthService> _logger;
    private readonly RegistrationPolicy _registration;
    private readonly OnboardingPolicy _policy;
    private readonly NotificationService _notifications;
    private readonly AccountLinkService _links;
    private readonly PasswordHasher<User> _passwordHasher = new();

    public AuthService(
        IRepository<User> users,
        DeveloperService developerService,
        JwtTokenService jwtTokenService,
        RegistrationPolicy registration,
        IOptions<OnboardingPolicy> policy,
        NotificationService notifications,
        AccountLinkService links,
        ILogger<AuthService> logger)
    {
        _users = users;
        _developerService = developerService;
        _jwtTokenService = jwtTokenService;
        _registration = registration;
        _policy = policy.Value;
        _notifications = notifications;
        _links = links;
        _logger = logger;
    }

    /// <summary>Ends every other session and returns a new one for the caller.</summary>
    public async Task<AuthResponse> ChangePasswordAsync(int userId, ChangePasswordRequest request)
    {
        var user = await FindUserAsync(item => item.UserId == userId && item.IsActive)
            ?? throw AppException.NotFound("Account was not found.");
        EnsureNotLocked(user);
        if (_passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
        {
            await RecordFailureAsync(user);
            // 400 rather than 401, which the dashboard treats as an expired session.
            throw AppException.Invalid("currentPassword", "Current password is incorrect.");
        }

        PasswordPolicy.Ensure(request.NewPassword, "newPassword");
        if (request.NewPassword == request.CurrentPassword)
        {
            throw AppException.Invalid("newPassword", "Choose a password different from the current one.");
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);
        user.SessionVersion++;
        user.FailedLoginCount = 0;
        user.LockedUntil = null;
        user.MustChangePassword = false;
        await _links.CancelAllAsync(userId);
        _notifications.PasswordChanged(user);
        await _users.SaveAsync();
        _logger.LogInformation("Password changed for user {UserId}", userId);
        return ToAuthResponse(user);
    }

    public async Task<AuthResponse?> LoginAsync(LoginRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await FindUserAsync(item => item.Email == email);

        if (user is null || !user.IsActive || user.InvitationPending)
        {
            _logger.LogWarning("Failed sign-in attempt");
            return null;
        }

        if (IsLocked(user))
        {
            _logger.LogWarning("Failed sign-in attempt");
            return null;
        }

        if (_passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            _logger.LogWarning("Failed sign-in attempt");
            await RecordFailureAsync(user);
            return null;
        }

        if (user.FailedLoginCount > 0 || user.LockedUntil is not null)
        {
            user.FailedLoginCount = 0;
            user.LockedUntil = null;
            await _users.SaveAsync();
        }

        if (!user.EmailVerified)
        {
            throw new AppException(StatusCodes.Status403Forbidden, "Verify your email address before signing in. Check your inbox for the verification link.",
                "verification");
        }

        return ToAuthResponse(user);
    }

    /// <summary>Public registration only creates Developer accounts.</summary>
    public async Task<AuthResponse> RegisterDeveloperAsync(RegisterRequest request)
    {
        _registration.Ensure(request.Email);
        var created = await _developerService.RegisterAsync(request);
        var user = (await FindUserAsync(item => item.UserId == created.UserId))!;
        return user.EmailVerified
            ? ToAuthResponse(user)
            : new AuthResponse(string.Empty, user.Email, user.Role.RoleName, user.UserId, user.Developer?.DeveloperId, VerificationRequired: true);
    }

    public RegistrationOptions GetRegistrationOptions() =>
        new(_registration.AllowedDomains.Count > 0, _registration.AllowedDomains.ToList(), _links.CanSendLinks,
            AccountLinkLifetimes.Describe(AccountLinkLifetimes.Invitation));

    public async Task<CurrentUserResponse?> GetCurrentUserAsync(int userId)
    {
        var user = await FindUserAsync(item => item.UserId == userId);
        return user is null || !user.IsActive
            ? null
            : new CurrentUserResponse(user.Email, user.Role.RoleName, user.UserId, user.Developer?.DeveloperId, user.IsActive, user.MustChangePassword);
    }

    private static void EnsureNotLocked(User user)
    {
        if (IsLocked(user))
        {
            throw AppException.Invalid("currentPassword", "Current password is incorrect.");
        }
    }

    private static bool IsLocked(User user) => user.LockedUntil is { } until && until > DateTime.UtcNow;

    /// <summary>Counted per account in the database, so guesses spread over many addresses are limited too.</summary>
    private async Task RecordFailureAsync(User user)
    {
        var users = _users.Query().Where(item => item.UserId == user.UserId);
        await users.ExecuteUpdateAsync(update => update.SetProperty(item => item.FailedLoginCount, item => item.FailedLoginCount + 1));
        var limit = Math.Max(1, _policy.MaxFailedLogins);
        var until = DateTime.UtcNow + _policy.Lockout;
        var locked = await users.Where(item => item.FailedLoginCount >= limit)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.LockedUntil, until)
                .SetProperty(item => item.FailedLoginCount, 0));
        if (locked > 0)
        {
            _logger.LogWarning("Account {UserId} locked after repeated failed attempts", user.UserId);
            await _notifications.AccountLockedAsync(user, _policy.Lockout);
        }
    }

    private Task<User?> FindUserAsync(System.Linq.Expressions.Expression<Func<User, bool>> predicate) =>
        _users.Query()
            .Include(item => item.Role)
            .Include(item => item.Developer)
            .FirstOrDefaultAsync(predicate);

    private AuthResponse ToAuthResponse(User user) =>
        new(_jwtTokenService.CreateToken(user), user.Email, user.Role.RoleName, user.UserId, user.Developer?.DeveloperId, user.MustChangePassword);
}
