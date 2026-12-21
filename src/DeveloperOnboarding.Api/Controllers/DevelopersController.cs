using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/developers")]
public class DevelopersController : ControllerBase
{
    private readonly AppDbContext _db;

    public DevelopersController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<DeveloperDto>>> GetAll()
    {
        var developers = await _db.Developers
            .Include(item => item.User)
            .OrderBy(item => item.EmployeeCode)
            .Select(item => new DeveloperDto(item.DeveloperId, item.User.Email, item.EmployeeCode, item.OnboardingStatus, item.User.IsActive))
            .ToListAsync();

        return Ok(developers);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<DeveloperDto>> GetById(int id)
    {
        var developer = await _db.Developers.Include(item => item.User).FirstOrDefaultAsync(item => item.DeveloperId == id);
        if (developer is null)
        {
            return NotFound();
        }

        return Ok(new DeveloperDto(developer.DeveloperId, developer.User.Email, developer.EmployeeCode, developer.OnboardingStatus, developer.User.IsActive));
    }

    [HttpPost]
    public async Task<ActionResult<DeveloperDto>> Create(RegisterRequest request)
    {
        var role = await _db.Roles.FirstAsync(item => item.RoleName == "Developer");
        var email = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(item => item.Email == email))
        {
            return Conflict(new { message = "Email is already registered." });
        }

        var employeeCode = string.IsNullOrWhiteSpace(request.EmployeeCode) ? null : request.EmployeeCode.Trim();
        if (employeeCode is not null && await _db.Developers.AnyAsync(item => item.EmployeeCode == employeeCode))
        {
            return Conflict(new { message = "Employee code is already in use." });
        }

        var user = new User
        {
            Email = email,
            RoleId = role.RoleId,
            IsActive = true
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, request.Password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        var developer = new Developer
        {
            UserId = user.UserId,
            EmployeeCode = employeeCode ?? $"DEV-{user.UserId:0000}",
            OnboardingStatus = "Pending"
        };
        _db.Developers.Add(developer);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = developer.DeveloperId },
            new DeveloperDto(developer.DeveloperId, user.Email, developer.EmployeeCode, developer.OnboardingStatus, user.IsActive));
    }

    [HttpPost("{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id)
    {
        var developer = await _db.Developers.Include(item => item.User).FirstOrDefaultAsync(item => item.DeveloperId == id);
        if (developer is null)
        {
            return NotFound();
        }

        developer.User.IsActive = false;
        await _db.SaveChangesAsync();
        return Ok(new { message = "Developer account deactivated." });
    }
}
