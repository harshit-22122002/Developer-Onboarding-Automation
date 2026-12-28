using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using DeveloperOnboarding.Api.Entities;
using Microsoft.IdentityModel.Tokens;

namespace DeveloperOnboarding.Api.Services;

public class JwtTokenService
{
    public const string SessionVersionClaim = "sessionVersion";
    public const string SessionIdClaim = "sessionId";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    private readonly IConfiguration _configuration;

    public JwtTokenService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public string CreateToken(User user)
    {
        var key = _configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is missing.");
        var issuer = _configuration["Jwt:Issuer"];
        var audience = _configuration["Jwt:Audience"];
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Role, user.Role.RoleName),
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(SessionVersionClaim, user.SessionVersion.ToString()),
            new(SessionIdClaim, Guid.NewGuid().ToString("N"))
        };

        if (user.Developer is not null)
        {
            claims.Add(new Claim("developerId", user.Developer.DeveloperId.ToString()));
        }

        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            expires: DateTime.UtcNow + Lifetime,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
