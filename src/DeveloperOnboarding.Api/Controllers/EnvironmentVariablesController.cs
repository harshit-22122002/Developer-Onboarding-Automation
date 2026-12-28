using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api")]
public class EnvironmentVariablesController : ControllerBase
{
    private readonly EnvironmentVariableService _variables;

    public EnvironmentVariablesController(EnvironmentVariableService variables)
    {
        _variables = variables;
    }

    [HttpPost("projects/{id:int}/environment-variables")]
    public async Task<ActionResult<EnvironmentVariableDto>> Add(int id, SaveEnvironmentVariableRequest request) =>
        Ok(await _variables.AddAsync(id, request));

    [HttpPost("projects/{id:int}/environment-variables/import")]
    public async Task<ActionResult<List<EnvironmentVariableDto>>> Import(int id, ImportEnvironmentVariablesRequest request) =>
        Ok(await _variables.ImportAsync(id, request));

    [HttpPost("environment-variables/{id:int}/reveal")]
    public async Task<ActionResult<EnvironmentVariableDto>> Reveal(int id) => Ok(await _variables.RevealAsync(id));

    [HttpPut("environment-variables/{id:int}")]
    public async Task<ActionResult<EnvironmentVariableDto>> Update(int id, SaveEnvironmentVariableRequest request) =>
        Ok(await _variables.UpdateAsync(id, request));

    [HttpDelete("environment-variables/{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await _variables.DeleteAsync(id);
        return Ok(new { message = "Environment variable removed." });
    }
}
