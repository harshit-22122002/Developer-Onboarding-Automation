using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Roles = RoleNames.Admin)]
public class TemplatesController : ControllerBase
{
    private readonly TemplateService _templates;

    public TemplatesController(TemplateService templates)
    {
        _templates = templates;
    }

    [HttpGet("templates")]
    public async Task<ActionResult<List<SetupTemplateDto>>> GetAll() => Ok(await _templates.GetAllAsync());

    [HttpPost("templates")]
    public async Task<ActionResult<SetupTemplateDto>> Create(SaveTemplateRequest request) => Ok(await _templates.CreateAsync(request));

    [HttpPut("templates/{id:int}")]
    public async Task<ActionResult<SetupTemplateDto>> Update(int id, SaveTemplateRequest request) =>
        Ok(await _templates.UpdateAsync(id, request));

    [HttpDelete("templates/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await _templates.DeleteAsync(id);
        return Ok(new { message = "Template deleted." });
    }

    [HttpPost("projects/{projectId:int}/templates/{id:int}")]
    public async Task<ActionResult<ApplyTemplateResult>> Apply(int projectId, int id) => Ok(await _templates.ApplyAsync(projectId, id));
}
