using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class AuthService
{
    private readonly AppDbContext _db;
    private readonly JwtTokenService _jwtTokenService;
    private readonly PasswordHasher<User> _passwordHasher = new();

    public AuthService(AppDbContext db, JwtTokenService jwtTokenService)
    {
        _db = db;
        _jwtTokenService = jwtTokenService;
    }

    public async Task<AuthResponse?> LoginAsync(LoginRequest request)
    {
        var email = NormalizeEmail(request.Email);
        var user = await FindUserAsync(email);

        if (user is null || !user.IsActive)
        {
            return null;
        }

        var result = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            return null;
        }

        return ToAuthResponse(user);
    }

    public async Task<AuthResponse> RegisterDeveloperAsync(RegisterRequest request)
    {
        var email = NormalizeEmail(request.Email);
        var role = await _db.Roles.FirstOrDefaultAsync(item => item.RoleName == "Developer")
            ?? throw new InvalidOperationException("Developer role was not found.");

        if (await _db.Users.AnyAsync(item => item.Email == email))
        {
            throw new InvalidOperationException("Email is already registered.");
        }

        if (!string.IsNullOrWhiteSpace(request.EmployeeCode)
            && await _db.Developers.AnyAsync(item => item.EmployeeCode == request.EmployeeCode.Trim()))
        {
            throw new InvalidOperationException("Employee code is already in use.");
        }

        var user = new User
        {
            Email = email,
            RoleId = role.RoleId,
            IsActive = true
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, request.Password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        _db.Developers.Add(new Developer
        {
            UserId = user.UserId,
            EmployeeCode = string.IsNullOrWhiteSpace(request.EmployeeCode) ? $"DEV-{user.UserId:0000}" : request.EmployeeCode.Trim(),
            OnboardingStatus = "Pending"
        });
        await _db.SaveChangesAsync();

        user = await FindUserAsync(email) ?? throw new InvalidOperationException("Registered user could not be loaded.");
        return ToAuthResponse(user);
    }

    public async Task<CurrentUserResponse?> GetCurrentUserAsync(int userId)
    {
        var user = await _db.Users
            .Include(item => item.Role)
            .Include(item => item.Developer)
            .FirstOrDefaultAsync(item => item.UserId == userId);

        if (user is null || !user.IsActive)
        {
            return null;
        }

        return new CurrentUserResponse(user.Email, user.Role.RoleName, user.UserId, user.Developer?.DeveloperId, user.IsActive);
    }

    private Task<User?> FindUserAsync(string email)
    {
        return _db.Users
            .Include(item => item.Role)
            .Include(item => item.Developer)
            .FirstOrDefaultAsync(item => item.Email == email);
    }

    private AuthResponse ToAuthResponse(User user)
    {
        return new AuthResponse(
            _jwtTokenService.CreateToken(user),
            user.Email,
            user.Role.RoleName,
            user.UserId,
            user.Developer?.DeveloperId);
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
