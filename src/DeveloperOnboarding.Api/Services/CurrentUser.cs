using System.Security.Claims;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Entities;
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

    private ClaimsPrincipal User => _httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();

    public int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    public string Email => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    public bool IsAdmin => User.IsInRole(RoleNames.Admin);

    public async Task<int?> GetDeveloperIdAsync()
    {
        var userId = UserId;
        return await _db.Developers
            .Where(item => item.UserId == userId && item.User.IsActive)
            .Select(item => (int?)item.DeveloperId)
            .FirstOrDefaultAsync();
    }

    public async Task<int> RequireDeveloperIdAsync() =>
        await GetDeveloperIdAsync() ?? throw AppException.Forbidden("A developer profile is required for this action.");

    /// <summary>Null means "all developers" (admin). Developers are always limited to their own id.</summary>
    public async Task<int?> DeveloperScopeAsync() => IsAdmin ? null : await RequireDeveloperIdAsync();
}
