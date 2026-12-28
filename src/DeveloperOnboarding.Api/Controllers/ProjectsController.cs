using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api")]
public class ProjectsController : ControllerBase
{
    private readonly ProjectService _projects;
    private readonly RequirementService _requirements;
    private readonly OnboardingProgressService _progress;
    private readonly EnvironmentVariableService _environmentVariables;

    public ProjectsController(ProjectService projects, RequirementService requirements, OnboardingProgressService progress,
        EnvironmentVariableService environmentVariables)
    {
        _environmentVariables = environmentVariables;
        _projects = projects;
        _requirements = requirements;
        _progress = progress;
    }

    [HttpGet("projects")]
    public async Task<ActionResult<List<ProjectDto>>> GetAll() => Ok(await _projects.GetAllAsync());

    [HttpGet("projects/{id:int}")]
    public async Task<ActionResult<ProjectDetailDto>> GetById(int id) => Ok(await _projects.GetDetailAsync(id));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects")]
    public async Task<ActionResult<ProjectDetailDto>> Create(SaveProjectRequest request)
    {
        var project = await _projects.CreateAsync(request);
        return CreatedAtAction(nameof(GetById), new { id = project.ProjectId }, project);
    }

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPut("projects/{id:int}")]
    public async Task<ActionResult<ProjectDetailDto>> Update(int id, SaveProjectRequest request) =>
        Ok(await _projects.UpdateAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("projects/{id:int}")]
    public async Task<IActionResult> Delete(int id) => Ok(new { message = await _projects.DeleteAsync(id) });

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects/{id:int}/developers/{developerId:int}")]
    public async Task<IActionResult> Assign(int id, int developerId)
    {
        var warnings = await _projects.AssignAsync(id, developerId);
        await _progress.RefreshAsync(developerId);
        return Ok(new { message = "Developer assigned.", warnings });
    }

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("projects/{id:int}/developers/{developerId:int}")]
    public async Task<IActionResult> Unassign(int id, int developerId)
    {
        await _projects.UnassignAsync(id, developerId);
        await _progress.RefreshAsync(developerId);
        return Ok(new { message = "Developer removed from the project." });
    }

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects/{id:int}/repositories")]
    public async Task<ActionResult<RepositoryDto>> AddRepository(int id, SaveRepositoryRequest request) =>
        Ok(await _projects.AddRepositoryAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPut("repositories/{id:int}")]
    public async Task<ActionResult<RepositoryDto>> UpdateRepository(int id, SaveRepositoryRequest request) =>
        Ok(await _projects.UpdateRepositoryAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("repositories/{id:int}")]
    public async Task<IActionResult> DeleteRepository(int id)
    {
        await _projects.DeleteRepositoryAsync(id);
        return Ok(new { message = "Repository removed." });
    }

    [HttpGet("projects/{id:int}/requirements")]
    public async Task<ActionResult<List<RequirementDto>>> GetRequirements(int id) => Ok(await _requirements.GetAsync(id));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects/{id:int}/requirements")]
    public async Task<ActionResult<RequirementDto>> AddRequirement(int id, SaveRequirementRequest request) =>
        Ok(await _requirements.AddAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPut("requirements/{id:int}")]
    public async Task<ActionResult<RequirementDto>> UpdateRequirement(int id, SaveRequirementRequest request) =>
        Ok(await _requirements.UpdateAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("requirements/{id:int}")]
    public async Task<IActionResult> DeleteRequirement(int id)
    {
        await _requirements.DeleteAsync(id);
        return Ok(new { message = "Requirement removed." });
    }

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects/{id:int}/environment-variables")]
    public async Task<ActionResult<EnvironmentVariableDto>> AddEnvironmentVariable(int id, SaveEnvironmentVariableRequest request) =>
        Ok(await _environmentVariables.AddAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("projects/{id:int}/environment-variables/import")]
    public async Task<ActionResult<List<EnvironmentVariableDto>>> ImportEnvironmentVariables(int id, ImportEnvironmentVariablesRequest request) =>
        Ok(await _environmentVariables.ImportAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPut("environment-variables/{id:int}")]
    public async Task<ActionResult<EnvironmentVariableDto>> UpdateEnvironmentVariable(int id, SaveEnvironmentVariableRequest request) =>
        Ok(await _environmentVariables.UpdateAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("environment-variables/{id:int}")]
    public async Task<IActionResult> DeleteEnvironmentVariable(int id)
    {
        await _environmentVariables.DeleteAsync(id);
        return Ok(new { message = "Environment variable removed." });
    }

    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new
    {
        software = SoftwareCatalog.Software.Select(item => new
        {
            item.Key,
            item.Name,
            item.ApprovedSource,
            item.SideBySide,
            available = item.Available is null ? null : new { item.Available.Oldest, item.Available.Newest, item.Available.Majors, description = item.Available.Describe() }
        }),
        settings = SoftwareCatalog.Settings,
        versionRules = VersionRules.All,
        dependencyTypes = DependencyTypes.All
    });
}
