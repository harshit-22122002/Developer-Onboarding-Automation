using DeveloperOnboarding.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/health")]
public class HealthController : ControllerBase
{
    private readonly AppDbContext _db;

    public HealthController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        const string service = "Developer Onboarding Automation API";
        return await _db.Database.CanConnectAsync(cancellationToken)
            ? Ok(new { status = "ok", service })
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new { status = "database unavailable", service });
    }
}
