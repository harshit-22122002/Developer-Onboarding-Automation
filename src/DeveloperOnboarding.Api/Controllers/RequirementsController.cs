using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api")]
public class RequirementsController : ControllerBase
{
    private readonly RequirementService _requirements;

    public RequirementsController(RequirementService requirements)
    {
        _requirements = requirements;
    }

    [HttpGet("projects/{id:int}/requirements")]
    public async Task<ActionResult<List<RequirementDto>>> GetAll(int id) => Ok(await _requirements.GetAsync(id));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects/{id:int}/requirements")]
    public async Task<ActionResult<RequirementDto>> Add(int id, SaveRequirementRequest request) =>
        Ok(await _requirements.AddAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPut("requirements/{id:int}")]
    public async Task<ActionResult<RequirementDto>> Update(int id, SaveRequirementRequest request) =>
        Ok(await _requirements.UpdateAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("requirements/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await _requirements.DeleteAsync(id);
        return Ok(new { message = "Requirement removed." });
    }

    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new
    {
        software = SoftwareCatalog.Software.Select(software => new
        {
            software.Key,
            software.Name,
            software.ApprovedSource,
            software.SideBySide,
            available = software.Available is { } available
                ? new { available.Oldest, available.Newest, available.Majors, description = available.Describe() }
                : null
        }),
        settings = SoftwareCatalog.Settings,
        versionRules = VersionRules.All,
        dependencyTypes = DependencyTypes.All
    });
}
