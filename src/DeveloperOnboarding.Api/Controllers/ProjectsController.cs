using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api/projects")]
public class ProjectsController : ControllerBase
{
    private readonly ProjectService _projects;
    private readonly ProjectAssignmentService _assignments;

    public ProjectsController(ProjectService projects, ProjectAssignmentService assignments)
    {
        _projects = projects;
        _assignments = assignments;
    }

    [HttpGet]
    public async Task<ActionResult<List<ProjectDto>>> GetAll() => Ok(await _projects.GetAllAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProjectDetailDto>> GetById(int id) => Ok(await _projects.GetDetailAsync(id));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost]
    public async Task<ActionResult<ProjectDetailDto>> Create(SaveProjectRequest request)
    {
        var project = await _projects.CreateAsync(request);
        return CreatedAtAction(nameof(GetById), new { id = project.ProjectId }, project);
    }

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPut("{id:int}")]
    public async Task<ActionResult<ProjectDetailDto>> Update(int id, SaveProjectRequest request) =>
        Ok(await _projects.UpdateAsync(id, request));

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id) => Ok(new { message = await _projects.DeleteAsync(id) });

    [Authorize(Roles = RoleNames.Admin)]
    [HttpPost("{id:int}/developers/{developerId:int}")]
    public async Task<IActionResult> Assign(int id, int developerId) =>
        Ok(new { message = "Developer assigned.", warnings = await _assignments.AssignAsync(id, developerId) });

    [Authorize(Roles = RoleNames.Admin)]
    [HttpDelete("{id:int}/developers/{developerId:int}")]
    public async Task<IActionResult> Unassign(int id, int developerId)
    {
        await _assignments.UnassignAsync(id, developerId);
        return Ok(new { message = "Developer removed from the project." });
    }
}
