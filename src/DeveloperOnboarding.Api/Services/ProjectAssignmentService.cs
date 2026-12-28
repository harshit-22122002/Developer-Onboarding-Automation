using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Assigns developers to projects and removes them again.</summary>
public class ProjectAssignmentService
{
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<DeveloperProject> _assignments;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly ProjectAccess _access;
    private readonly OnboardingProgressService _progress;
    private readonly ProjectChangeService _changes;
    private readonly NotificationService _notifications;

    public ProjectAssignmentService(IRepository<Developer> developers, IRepository<DeveloperProject> assignments,
        IRepository<OnboardingTask> tasks, ProjectAccess access, OnboardingProgressService progress, ProjectChangeService changes,
        NotificationService notifications)
    {
        _developers = developers;
        _assignments = assignments;
        _tasks = tasks;
        _access = access;
        _progress = progress;
        _changes = changes;
        _notifications = notifications;
    }

    public async Task<List<string>> AssignAsync(int projectId, int developerId)
    {
        var project = await _access.RequireAsync(projectId);
        var developer = await _developers.Query().FirstOrDefaultAsync(item => item.DeveloperId == developerId && item.User.IsActive)
            ?? throw AppException.NotFound("Active developer was not found.");

        if (await _assignments.Query().AnyAsync(link => link.ProjectId == projectId && link.DeveloperId == developerId))
        {
            throw AppException.Conflict("Developer is already assigned to this project.");
        }

        _assignments.Add(new DeveloperProject { ProjectId = projectId, DeveloperId = developerId, Developer = developer, Project = project });
        await _notifications.ProjectAssignedAsync(developerId, project);
        await _assignments.SaveAsync();
        await _progress.RefreshAsync(developerId);
        return await _changes.ConflictsAsync(developerId, projectId);
    }

    public async Task UnassignAsync(int projectId, int developerId)
    {
        var link = await _assignments.Query().Include(item => item.Project).Include(item => item.Developer)
                .FirstOrDefaultAsync(item => item.ProjectId == projectId && item.DeveloperId == developerId)
            ?? throw AppException.NotFound("Assignment was not found.");
        await _notifications.ProjectUnassignedAsync(developerId, link.Project.Name);
        _assignments.Remove(link);

        var openTasks = await _tasks.Query()
            .Where(task => task.Plan.ProjectId == projectId && task.Plan.DeveloperId == developerId
                && (task.Status == TaskStates.AwaitingApproval || task.Status == TaskStates.Approved))
            .ToListAsync();
        openTasks.ForEach(task => task.Skip("The developer was removed from the project."));
        await _assignments.SaveAsync();
        await _progress.RefreshAsync(developerId);
    }
}
