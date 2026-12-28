using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Security;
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
    private readonly AccountLinkService _links;
    private readonly SessionService _sessions;
    private readonly CurrentUser _currentUser;

    public AuthController(AuthService authService, AccountLinkService links, SessionService sessions, CurrentUser currentUser)
    {
        _authService = authService;
        _links = links;
        _sessions = sessions;
        _currentUser = currentUser;
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request) =>
        Ok(SessionCookie.Issue(HttpContext, await _authService.RegisterDeveloperAsync(request)));

    [AllowAnonymous]
    [HttpGet("registration")]
    public ActionResult<RegistrationOptions> Registration() => Ok(_authService.GetRegistrationOptions());

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
    {
        var response = await _authService.LoginAsync(request);
        return response is null ? Unauthorized(new { message = "Invalid email or password." }) : Ok(SessionCookie.Issue(HttpContext, response));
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
        var session = SessionCookie.Issue(HttpContext, await _authService.ChangePasswordAsync(_currentUser.UserId, request));
        return Ok(new { message = "Password changed. Other sessions were signed out.", session });
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await _sessions.RevokeAsync(User);
        SessionCookie.Clear(HttpContext);
        return Ok(new { message = "Signed out." });
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(EmailRequest request)
    {
        await _links.RequestPasswordResetAsync(request.Email);
        return Ok(new { message = "If an account uses this email address, a reset link is on its way." });
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(SetPasswordRequest request)
    {
        await _links.ResetPasswordAsync(request);
        return Ok(new { message = "Your password was changed. Sign in with the new password." });
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("accept-invitation")]
    public async Task<IActionResult> AcceptInvitation(SetPasswordRequest request)
    {
        await _links.AcceptInvitationAsync(request);
        return Ok(new { message = "Your account is ready. Sign in with your new password." });
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("verify-email")]
    public async Task<IActionResult> VerifyEmail(AccountLinkRequest request)
    {
        await _links.VerifyEmailAsync(request.Token);
        return Ok(new { message = "Your email address is verified. You can sign in now." });
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("resend-verification")]
    public async Task<IActionResult> ResendVerification(EmailRequest request)
    {
        await _links.ResendVerificationAsync(request.Email);
        return Ok(new { message = "If this address still needs verification, a new link is on its way." });
    }
}

public static class RateLimits
{
    /// <summary>Applied to sign-in, registration and device pairing to slow down guessing.</summary>
    public const string Credentials = "credentials";

    /// <summary>Limits AI analysis and plan generation per user.</summary>
    public const string Analysis = "analysis";
}
