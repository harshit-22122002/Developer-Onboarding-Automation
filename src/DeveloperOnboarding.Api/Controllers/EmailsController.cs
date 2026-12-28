using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

/// <summary>Lets administrators inspect notification emails and retry failed ones.</summary>
[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api/emails")]
public class EmailsController : ControllerBase
{
    private readonly EmailLogService _emails;

    public EmailsController(EmailLogService emails)
    {
        _emails = emails;
    }

    [HttpGet]
    public async Task<ActionResult<List<EmailDto>>> GetAll([FromQuery] string? status) => Ok(await _emails.GetAllAsync(status));

    [HttpPost("{id:int}/retry")]
    public async Task<ActionResult<EmailDto>> Retry(int id) => Ok(await _emails.RetryAsync(id));
}
