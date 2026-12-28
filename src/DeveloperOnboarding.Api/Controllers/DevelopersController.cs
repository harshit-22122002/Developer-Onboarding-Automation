using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api/developers")]
public class DevelopersController : ControllerBase
{
    private readonly DeveloperService _developers;

    public DevelopersController(DeveloperService developers)
    {
        _developers = developers;
    }

    [HttpGet]
    public async Task<ActionResult<List<DeveloperDto>>> GetAll() => Ok(await _developers.GetAllAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<DeveloperDto>> GetById(int id) => Ok(await _developers.GetAsync(id));

    [HttpPost]
    public async Task<ActionResult<DeveloperDto>> Create(CreateDeveloperRequest request)
    {
        var developer = await _developers.CreateAsync(request);
        return CreatedAtAction(nameof(GetById), new { id = developer.DeveloperId }, developer);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<DeveloperDto>> Update(int id, UpdateDeveloperRequest request) =>
        Ok(await _developers.UpdateAsync(id, request));

    [HttpPost("{id:int}/invitation")]
    public async Task<IActionResult> ResendInvitation(int id, [FromServices] AccountLinkService links)
    {
        await links.ResendInvitationAsync(id);
        return Ok(new { message = "A new invitation is on its way." });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) => Ok(new { message = await _developers.DeleteAsync(id) });
}
