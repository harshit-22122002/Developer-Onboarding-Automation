using System.Security.Claims;
using DeveloperOnboarding.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class CurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly AppDbContext _db;

    public CurrentUser(IHttpContextAccessor httpContextAccessor, AppDbContext db)
    {
        _httpContextAccessor = httpContextAccessor;
        _db = db;
    }

    private ClaimsPrincipal User =>
        _httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();

    public int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");

    public string Role => User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

    public int? DeveloperId
    {
        get
        {
            var value = User.FindFirstValue("developerId");
            return int.TryParse(value, out var developerId) ? developerId : null;
        }
    }

    public bool IsAdmin => User.IsInRole("Admin") || string.Equals(Role, "Admin", StringComparison.OrdinalIgnoreCase);

    public bool IsDeveloper => User.IsInRole("Developer") || string.Equals(Role, "Developer", StringComparison.OrdinalIgnoreCase);

    public Task<int?> GetDeveloperIdAsync()
    {
        if (UserId <= 0)
        {
            return Task.FromResult<int?>(null);
        }

        return _db.Developers
            .Where(item => item.UserId == UserId && item.User.IsActive)
            .Select(item => (int?)item.DeveloperId)
            .FirstOrDefaultAsync();
    }
}
