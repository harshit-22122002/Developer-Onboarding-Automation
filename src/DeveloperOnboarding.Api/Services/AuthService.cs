using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class AuthService
{
    private readonly IRepository<User> _users;
    private readonly DeveloperService _developerService;
    private readonly JwtTokenService _jwtTokenService;
    private readonly ILogger<AuthService> _logger;
    private readonly RegistrationPolicy _registration;
    private readonly PasswordHasher<User> _passwordHasher = new();

    public AuthService(
        IRepository<User> users,
        DeveloperService developerService,
        JwtTokenService jwtTokenService,
        RegistrationPolicy registration,
        ILogger<AuthService> logger)
    {
        _users = users;
        _developerService = developerService;
        _jwtTokenService = jwtTokenService;
        _registration = registration;
        _logger = logger;
    }

    public async Task ChangePasswordAsync(int userId, ChangePasswordRequest request)
    {
        var user = await _users.Query().FirstOrDefaultAsync(item => item.UserId == userId && item.IsActive)
            ?? throw AppException.NotFound("Account was not found.");
        if (_passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationResult.Failed)
        {
            // 400 rather than 401, which the dashboard treats as an expired session.
            throw AppException.BadRequest("Current password is incorrect.");
        }

        PasswordPolicy.Ensure(request.NewPassword);
        if (request.NewPassword == request.CurrentPassword)
        {
            throw AppException.BadRequest("Choose a password different from the current one.");
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, request.NewPassword);
        await _users.SaveAsync();
        _logger.LogInformation("Password changed for user {UserId}", userId);
    }

    public async Task<AuthResponse?> LoginAsync(LoginRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await FindUserAsync(item => item.Email == email);

        if (user is null || !user.IsActive
            || _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            _logger.LogWarning("Failed sign-in attempt");
            return null;
        }

        return ToAuthResponse(user);
    }

    /// <summary>Public registration only creates Developer accounts.</summary>
    public async Task<AuthResponse> RegisterDeveloperAsync(RegisterRequest request)
    {
        _registration.Ensure(request.Email);
        var created = await _developerService.CreateAccountAsync(request.Email, request.Password, request.FullName, employeeCode: null);
        return ToAuthResponse((await FindUserAsync(item => item.UserId == created.UserId))!);
    }

    public async Task<CurrentUserResponse?> GetCurrentUserAsync(int userId)
    {
        var user = await FindUserAsync(item => item.UserId == userId);
        return user is null || !user.IsActive
            ? null
            : new CurrentUserResponse(user.Email, user.Role.RoleName, user.UserId, user.Developer?.DeveloperId, user.IsActive);
    }

    private Task<User?> FindUserAsync(System.Linq.Expressions.Expression<Func<User, bool>> predicate) =>
        _users.Query()
            .Include(item => item.Role)
            .Include(item => item.Developer)
            .FirstOrDefaultAsync(predicate);

    private AuthResponse ToAuthResponse(User user) =>
        new(_jwtTokenService.CreateToken(user), user.Email, user.Role.RoleName, user.UserId, user.Developer?.DeveloperId);
}
