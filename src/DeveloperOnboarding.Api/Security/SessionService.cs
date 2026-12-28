using System.Security.Claims;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Security;

public class SessionService
{
    private readonly AppDbContext _db;

    public SessionService(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Returns the account behind a valid session, or null when the session has ended.</summary>
    public async Task<User?> FindActiveUserAsync(ClaimsPrincipal? principal)
    {
        // Tokens issued before session versions existed count as version 0.
        var claim = principal?.FindFirstValue(JwtTokenService.SessionVersionClaim) ?? "0";
        if (!int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !int.TryParse(claim, out var sessionVersion))
        {
            return null;
        }

        var sessionId = principal!.FindFirstValue(JwtTokenService.SessionIdClaim);
        return await _db.Users.AsNoTracking().FirstOrDefaultAsync(user => user.UserId == userId && user.IsActive
            && user.SessionVersion == sessionVersion
            && (sessionId == null || !_db.RevokedSessions.Any(revoked => revoked.SessionId == sessionId)));
    }

    public async Task RevokeAsync(ClaimsPrincipal principal)
    {
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return;
        }

        var sessionId = principal.FindFirstValue(JwtTokenService.SessionIdClaim);
        if (sessionId is null)
        {
            // Tokens from before session ids can only be ended together with the account's other sessions.
            await _db.Users.Where(user => user.UserId == userId)
                .ExecuteUpdateAsync(update => update.SetProperty(user => user.SessionVersion, user => user.SessionVersion + 1));
            return;
        }

        var now = DateTime.UtcNow;
        await _db.RevokedSessions.Where(revoked => revoked.ExpiresAt < now).ExecuteDeleteAsync();
        if (await _db.RevokedSessions.AnyAsync(revoked => revoked.SessionId == sessionId))
        {
            return;
        }

        _db.RevokedSessions.Add(new RevokedSession { SessionId = sessionId, ExpiresAt = now + JwtTokenService.Lifetime + TimeSpan.FromMinutes(5) });
        await _db.SaveChangesAsync();
    }
}
