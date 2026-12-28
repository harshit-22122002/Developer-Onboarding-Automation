using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _authService;
    private readonly CurrentUser _currentUser;

    public AuthController(AuthService authService, CurrentUser currentUser)
    {
        _authService = authService;
        _currentUser = currentUser;
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request) =>
        Ok(await _authService.RegisterDeveloperAsync(request));

    [AllowAnonymous]
    [HttpGet("registration")]
    public ActionResult<RegistrationOptions> Registration() => Ok(_authService.GetRegistrationOptions());

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
    {
        var response = await _authService.LoginAsync(request);
        return response is null ? Unauthorized(new { message = "Invalid email or password." }) : Ok(response);
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me()
    {
        var user = await _authService.GetCurrentUserAsync(_currentUser.UserId);
        return user is null ? Unauthorized(new { message = "The current account is not active." }) : Ok(user);
    }

    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var session = await _authService.ChangePasswordAsync(_currentUser.UserId, request);
        return Ok(new { message = "Password changed. Other sessions were signed out.", session });
    }

    [HttpPost("logout")]
    public IActionResult Logout() => Ok(new { message = "Signed out." });
}

public static class RateLimits
{
    /// <summary>Applied to sign-in, registration and device pairing to slow down guessing.</summary>
    public const string Credentials = "credentials";

    /// <summary>Limits AI analysis and plan generation per user.</summary>
    public const string Analysis = "analysis";
}
