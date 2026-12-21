using DeveloperOnboarding.Api.Data;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/projects")]
public class ProjectsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly CurrentUser _currentUser;

    public ProjectsController(AppDbContext db, CurrentUser currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ProjectDto>>> GetAll()
    {
        var query = await AccessibleProjectsAsync();
        var projects = await query
            .OrderBy(item => item.Name)
            .Select(item => new ProjectDto(item.ProjectId, item.Name, item.Description, item.Instructions))
            .ToListAsync();

        return Ok(projects);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProjectDto>> GetById(int id)
    {
        var query = await AccessibleProjectsAsync();
        var project = await query.FirstOrDefaultAsync(item => item.ProjectId == id);
        if (project is null)
        {
            return NotFound(new { message = "Project was not found or is not assigned to this account." });
        }

        return Ok(new ProjectDto(project.ProjectId, project.Name, project.Description, project.Instructions));
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<ActionResult<ProjectDto>> Create(ProjectDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(new { message = "Project name is required." });
        }

        var project = new Project
        {
            Name = request.Name.Trim(),
            Description = request.Description,
            Instructions = request.Instructions
        };
        _db.Projects.Add(project);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = project.ProjectId },
            new ProjectDto(project.ProjectId, project.Name, project.Description, project.Instructions));
    }

    private async Task<IQueryable<Project>> AccessibleProjectsAsync()
    {
        if (_currentUser.IsAdmin)
        {
            return _db.Projects;
        }

        var developerId = await _currentUser.GetDeveloperIdAsync();
        if (developerId is int assignedDeveloperId)
        {
            return _db.Projects.Where(project =>
                project.DeveloperProjects.Any(assignment => assignment.DeveloperId == assignedDeveloperId));
        }

        return _db.Projects.Where(_ => false);
    }
}
