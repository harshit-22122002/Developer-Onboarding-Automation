using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api")]
public class RepositoriesController : ControllerBase
{
    private readonly ProjectRepositoryService _repositories;

    public RepositoriesController(ProjectRepositoryService repositories)
    {
        _repositories = repositories;
    }

    [HttpPost("projects/{id:int}/repositories")]
    public async Task<ActionResult<RepositoryDto>> Add(int id, SaveRepositoryRequest request) =>
        Ok(await _repositories.AddAsync(id, request));

    [HttpPut("repositories/{id:int}")]
    public async Task<ActionResult<RepositoryDto>> Update(int id, SaveRepositoryRequest request) =>
        Ok(await _repositories.UpdateAsync(id, request));

    [HttpDelete("repositories/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await _repositories.DeleteAsync(id);
        return Ok(new { message = "Repository removed." });
    }
}
