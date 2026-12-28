using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api/monitoring")]
[Authorize(Roles = RoleNames.Admin)]
public class MonitoringController : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<MonitoringDto>> Get([FromServices] MonitoringService monitoring) => Ok(await monitoring.GetAsync());

    [HttpPost("offboardings/{id:int}/rotated")]
    public async Task<IActionResult> MarkRotated(int id, [FromServices] OffboardingService offboarding)
    {
        await offboarding.MarkSecretsRotatedAsync(id);
        return Ok(new { message = "Secrets marked as rotated." });
    }
}

/// <summary>Used by a revoked device that still has to remove project secrets. The service checks the device key.</summary>
[ApiController]
[Route("api/agent/cleanup")]
[AllowAnonymous]
[EnableRateLimiting(RateLimits.Credentials)]
public class CleanupController : ControllerBase
{
    private readonly OffboardingService _offboarding;

    public CleanupController(OffboardingService offboarding)
    {
        _offboarding = offboarding;
    }

    [HttpGet]
    public async Task<ActionResult<CleanupRequest>> Get() =>
        Ok(await _offboarding.GetCleanupAsync(Request.Headers[DeviceHeaders.DeviceId], Request.Headers[DeviceHeaders.DeviceKey]));

    [HttpPost]
    public async Task<IActionResult> Finish(CleanupResult result)
    {
        await _offboarding.FinishCleanupAsync(Request.Headers[DeviceHeaders.DeviceId], Request.Headers[DeviceHeaders.DeviceKey], result);
        return Ok(new { message = "Cleanup recorded." });
    }
}
