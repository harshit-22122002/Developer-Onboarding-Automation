using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CurrentUser _currentUser;

    public DashboardController(AppDbContext db, CurrentUser currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("admin")]
    public async Task<IActionResult> GetAdminSummary()
    {
        return Ok(new
        {
            developers = await _db.Developers.CountAsync(),
            projects = await _db.Projects.CountAsync(),
            connectedDevices = await _db.Devices.CountAsync(item => item.Status == "Connected"),
            pendingOnboarding = await _db.Developers.CountAsync(item => item.OnboardingStatus != "Completed")
        });
    }

    [Authorize(Roles = "Developer")]
    [HttpGet("developer")]
    public async Task<IActionResult> GetDeveloperSummary()
    {
        var developerId = await _currentUser.GetDeveloperIdAsync();
        if (developerId is not int assignedDeveloperId)
        {
            return Forbid();
        }

        var developer = await _db.Developers.FirstOrDefaultAsync(item => item.DeveloperId == assignedDeveloperId);
        if (developer is null)
        {
            return NotFound(new { message = "Developer profile was not found." });
        }

        var assignedProjects = await _db.DeveloperProjects.CountAsync(item => item.DeveloperId == assignedDeveloperId);
        return Ok(new
        {
            employeeCode = developer.EmployeeCode,
            onboardingStatus = developer.OnboardingStatus,
            assignedProjects
        });
    }
}
