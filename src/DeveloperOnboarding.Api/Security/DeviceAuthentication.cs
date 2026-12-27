using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Security;

public static class SecretHasher
{
    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static bool Matches(string value, string expectedHash) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(value)),
            Encoding.ASCII.GetBytes(expectedHash));

    public static string NewDeviceKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Eight characters without look-alikes (no 0/O or 1/I).</summary>
    public static string NewPairingCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return string.Create(8, alphabet, (span, chars) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                span[index] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
            }
        });
    }
}

/// <summary>Authenticates the Local Agent with the key issued when the device was paired.</summary>
public class DeviceAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "Device";
    public const string DeviceIdClaim = "deviceId";
    public const string DeveloperIdClaim = "developerId";

    private readonly AppDbContext _db;

    public DeviceAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        AppDbContext db) : base(options, logger, encoder)
    {
        _db = db;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!int.TryParse(Request.Headers[DeviceHeaders.DeviceId], out var deviceId))
        {
            return AuthenticateResult.NoResult();
        }

        var key = Request.Headers[DeviceHeaders.DeviceKey].ToString();
        var device = await _db.Devices
            .AsNoTracking()
            .Where(item => item.DeviceId == deviceId && item.RevokedAt == null && item.Developer.User.IsActive)
            .Select(item => new { item.DeviceId, item.DeveloperId, item.SecretHash })
            .FirstOrDefaultAsync();

        if (device is null || string.IsNullOrEmpty(key) || !SecretHasher.Matches(key, device.SecretHash))
        {
            Logger.LogWarning("Rejected device credentials for device {DeviceId}", deviceId);
            return AuthenticateResult.Fail("Invalid or revoked device credentials.");
        }

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(DeviceIdClaim, device.DeviceId.ToString()),
            new Claim(DeveloperIdClaim, device.DeveloperId.ToString()),
            new Claim(ClaimTypes.Role, RoleNames.Agent)
        }, SchemeName);

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

public static class DevicePrincipalExtensions
{
    public static int DeviceId(this ClaimsPrincipal principal) =>
        int.Parse(principal.FindFirstValue(DeviceAuthenticationHandler.DeviceIdClaim)!);
}
