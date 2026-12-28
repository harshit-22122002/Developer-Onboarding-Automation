using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Reads, creates, updates and removes projects.</summary>
public class ProjectService
{
    private readonly IRepository<Project> _projects;
    private readonly IRepository<DeveloperProject> _assignments;
    private readonly IRepository<SetupPlan> _plans;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly ProjectAccess _access;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingProgressService _progress;
    private readonly EnvironmentVariableService _environmentVariables;
    private readonly ProjectChangeService _changes;
    private readonly NotificationService _notifications;
    private readonly TemplateService _templates;

    public ProjectService(
        IRepository<Project> projects,
        IRepository<DeveloperProject> assignments,
        IRepository<SetupPlan> plans,
        IRepository<OnboardingTask> tasks,
        ProjectAccess access,
        CurrentUser currentUser,
        OnboardingProgressService progress,
        EnvironmentVariableService environmentVariables,
        ProjectChangeService changes,
        NotificationService notifications,
        TemplateService templates)
    {
        _templates = templates;
        _projects = projects;
        _assignments = assignments;
        _plans = plans;
        _tasks = tasks;
        _access = access;
        _currentUser = currentUser;
        _progress = progress;
        _environmentVariables = environmentVariables;
        _changes = changes;
        _notifications = notifications;
    }

    public async Task<List<ProjectDto>> GetAllAsync() =>
        await (await _access.AccessibleAsync())
            .OrderBy(project => project.Name)
            .Select(project => new ProjectDto(project.ProjectId, project.Name, project.Description, project.Instructions,
                project.DeveloperProjects.Count, project.Requirements.Count, project.Repositories.Count))
            .ToListAsync();

    public async Task<ProjectDetailDto> GetDetailAsync(int projectId)
    {
        await _access.RequireAsync(projectId);
        var project = await _projects.Query()
            .Include(item => item.Repositories)
            .Include(item => item.Requirements)
            .Include(item => item.EnvironmentVariables)
            .AsSplitQuery()
            .FirstAsync(item => item.ProjectId == projectId);

        var admin = _currentUser.IsAdmin;
        return new ProjectDetailDto(project.ProjectId, project.Name, project.Description, project.Instructions,
            project.Repositories.OrderBy(repository => repository.Name).Select(ProjectRepositoryService.ToDto).ToList(),
            project.Requirements.OrderBy(requirement => requirement.SoftwareName).Select(RequirementService.ToDto).ToList(),
            admin ? await LoadDevelopersAsync(projectId) : new List<AssignedDeveloperDto>(),
            project.EnvironmentVariables.OrderBy(variable => variable.Name, StringComparer.Ordinal)
                .Select(variable => admin ? _environmentVariables.ToMaskedDto(variable) : EnvironmentVariableService.ToDto(variable))
                .ToList(),
            project.Revision,
            project.GetWorkspaceFolder(),
            admin
                ? await _changes.ProjectConflictsAsync(projectId)
                : await _changes.ConflictsAsync(await _currentUser.RequireDeveloperIdAsync(), projectId));
    }

    private Task<List<AssignedDeveloperDto>> LoadDevelopersAsync(int projectId) =>
        _assignments.Query()
            .Where(link => link.ProjectId == projectId)
            .OrderBy(link => link.Developer.EmployeeCode)
            .Select(link => new AssignedDeveloperDto(link.DeveloperId, link.Developer.FullName, link.Developer.User.Email,
                link.Developer.OnboardingStatus, link.AssignedOn))
            .ToListAsync();

    public async Task<ProjectDetailDto> CreateAsync(SaveProjectRequest request)
    {
        var project = new Project();
        await ApplyAsync(project, request);
        project.FolderName = await NewFolderAsync(project.Name);
        if (request.TemplateId is { } templateId)
        {
            project.Requirements = await _templates.CopyForNewProjectAsync(templateId);
        }
        _projects.Add(project);
        await _projects.SaveAsync();
        return await GetDetailAsync(project.ProjectId);
    }

    /// <summary>A folder used by an archived project may still hold that project's files, so it gets a suffix.</summary>
    private async Task<string> NewFolderAsync(string name)
    {
        var taken = (await _projects.Query().Select(project => project.FolderName).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var folder = InputRules.ToFolderName(name);
        var candidate = folder;
        for (var suffix = 2; taken.Contains(candidate); suffix++)
        {
            candidate = InputRules.WithFolderSuffix(folder, suffix.ToString());
        }

        return candidate;
    }

    public async Task<ProjectDetailDto> UpdateAsync(int projectId, SaveProjectRequest request)
    {
        var project = await _access.RequireAsync(projectId);
        var revision = Revisions.Next(project.Revision, request.Revision, "project");
        await ApplyAsync(project, request);
        project.Revision = revision;
        await _projects.SaveAsync();
        return await GetDetailAsync(projectId);
    }

    /// <summary>Projects with onboarding history are archived so approvals and logs stay intact.</summary>
    public async Task<string> DeleteAsync(int projectId)
    {
        var project = await _access.RequireAsync(projectId);
        var assigned = await _assignments.Query().Where(link => link.ProjectId == projectId).Select(link => link.DeveloperId).ToListAsync();
        foreach (var developerId in assigned)
        {
            await _notifications.ProjectRemovedAsync(developerId, project.Name);
        }

        var hasHistory = await _plans.Query().AnyAsync(plan => plan.ProjectId == projectId);
        if (hasHistory)
        {
            await ArchiveAsync(project);
        }
        else
        {
            await LoadChildrenAsync(projectId);
            _projects.Remove(project);
        }

        await _projects.SaveAsync();
        foreach (var developerId in assigned)
        {
            await _progress.RefreshAsync(developerId);
        }

        return hasHistory ? "Project has onboarding history, so it was archived and its open tasks were skipped." : "Project deleted.";
    }

    private Task LoadChildrenAsync(int projectId) =>
        _projects.Query()
            .Include(project => project.Repositories)
            .Include(project => project.Requirements)
            .Include(project => project.EnvironmentVariables)
            .Include(project => project.DeveloperProjects)
            .FirstAsync(project => project.ProjectId == projectId);

    private async Task ArchiveAsync(Project project)
    {
        var projectId = project.ProjectId;
        project.IsArchived = true;
        await _environmentVariables.RemoveAllAsync(projectId);
        var openTasks = await _tasks.Query()
            .Where(task => task.Plan.ProjectId == projectId && TaskStates.Open.Contains(task.Status) && task.Status != TaskStates.Running)
            .ToListAsync();
        openTasks.ForEach(task => task.Skip("The project was archived."));
        _assignments.RemoveRange(await _assignments.Query().Where(link => link.ProjectId == projectId).ToListAsync());
    }

    private async Task ApplyAsync(Project project, SaveProjectRequest request)
    {
        var name = request.Name.Trim();
        if (await _projects.Query().AnyAsync(other => other.Name == name && !other.IsArchived && other.ProjectId != project.ProjectId))
        {
            throw AppException.Taken("name", "A project with this name already exists.");
        }

        var otherNames = await _projects.Query()
            .Where(other => !other.IsArchived && other.ProjectId != project.ProjectId)
            .Select(other => other.Name)
            .ToListAsync();
        FolderNameRules.EnsureFree(name, otherNames, "project");

        project.Name = name;
        project.Description = request.Description?.Trim() ?? string.Empty;
        project.Instructions = request.Instructions?.Trim() ?? string.Empty;
    }
}
