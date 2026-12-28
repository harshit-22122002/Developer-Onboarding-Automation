using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api")]
public class DashboardController : ControllerBase
{
    private readonly DashboardService _dashboard;

    public DashboardController(DashboardService dashboard)
    {
        _dashboard = dashboard;
    }

    [Authorize(Roles = RoleNames.Admin)]
    [HttpGet("dashboard/admin")]
    public async Task<ActionResult<AdminDashboardDto>> Admin() => Ok(await _dashboard.GetAdminAsync());

    [Authorize(Roles = RoleNames.Developer)]
    [HttpGet("dashboard/developer")]
    public async Task<ActionResult<DeveloperDashboardDto>> Developer() => Ok(await _dashboard.GetDeveloperAsync());

    [HttpGet("history")]
    public async Task<ActionResult<List<ActivityDto>>> History([FromQuery] string? type) => Ok(await _dashboard.GetHistoryAsync(type));
}
