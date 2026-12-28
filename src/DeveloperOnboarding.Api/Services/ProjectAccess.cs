using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Finds the projects the current user may see. Developers only see assigned projects.</summary>
public class ProjectAccess
{
    private readonly IRepository<Project> _projects;
    private readonly CurrentUser _currentUser;

    public ProjectAccess(IRepository<Project> projects, CurrentUser currentUser)
    {
        _projects = projects;
        _currentUser = currentUser;
    }

    public async Task<IQueryable<Project>> AccessibleAsync()
    {
        var query = _projects.Query().Where(project => !project.IsArchived);
        var developerId = await _currentUser.DeveloperScopeAsync();
        return developerId is null
            ? query
            : query.Where(project => project.DeveloperProjects.Any(link => link.DeveloperId == developerId));
    }

    /// <summary>Unassigned projects look the same as missing ones so ids cannot be probed.</summary>
    public async Task<Project> RequireAsync(int projectId) =>
        await (await AccessibleAsync()).FirstOrDefaultAsync(project => project.ProjectId == projectId)
        ?? throw AppException.NotFound("Project was not found or is not assigned to this account.");

    /// <summary>"web app" and "web-app" would be cloned into the same folder.</summary>
    public static void EnsureFolderIsFree(string name, IEnumerable<string> otherNames, string kind)
    {
        var folder = InputRules.ToFolderName(name);
        if (otherNames.Any(other => string.Equals(InputRules.ToFolderName(other), folder, StringComparison.OrdinalIgnoreCase)))
        {
            throw AppException.Taken("name", $"Another {kind} already uses the folder name \"{folder}\". Choose a different name.");
        }
    }
}
