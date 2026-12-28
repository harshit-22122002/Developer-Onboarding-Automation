using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Projects, their repositories and developer assignments. Developers only see assigned projects.</summary>
public class ProjectService
{
    private readonly IRepository<Project> _projects;
    private readonly IRepository<Entities.Repository> _repositories;
    private readonly IRepository<Developer> _developers;
    private readonly IRepository<DeveloperProject> _assignments;
    private readonly IRepository<AIPlan> _plans;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly CurrentUser _currentUser;
    private readonly OnboardingProgressService _progress;
    private readonly EnvironmentVariableService _environmentVariables;
    private readonly ProjectChangeService _changes;
    private readonly NotificationService _notifications;

    public ProjectService(
        IRepository<Project> projects,
        IRepository<Entities.Repository> repositories,
        IRepository<Developer> developers,
        IRepository<DeveloperProject> assignments,
        IRepository<AIPlan> plans,
        IRepository<OnboardingTask> tasks,
        CurrentUser currentUser,
        OnboardingProgressService progress,
        EnvironmentVariableService environmentVariables,
        ProjectChangeService changes,
        NotificationService notifications)
    {
        _notifications = notifications;
        _changes = changes;
        _progress = progress;
        _environmentVariables = environmentVariables;
        _projects = projects;
        _repositories = repositories;
        _developers = developers;
        _assignments = assignments;
        _plans = plans;
        _tasks = tasks;
        _currentUser = currentUser;
    }

    public async Task<IQueryable<Project>> AccessibleAsync()
    {
        var query = _projects.Query().Where(item => !item.IsArchived);
        var developerId = await _currentUser.DeveloperScopeAsync();
        return developerId is null
            ? query
            : query.Where(item => item.DeveloperProjects.Any(link => link.DeveloperId == developerId));
    }

    /// <summary>Unassigned projects look the same as missing ones so ids cannot be probed.</summary>
    public async Task<Project> RequireAccessAsync(int projectId) =>
        await (await AccessibleAsync()).FirstOrDefaultAsync(item => item.ProjectId == projectId)
        ?? throw AppException.NotFound("Project was not found or is not assigned to this account.");

    public async Task<List<ProjectDto>> GetAllAsync() =>
        await (await AccessibleAsync())
            .OrderBy(item => item.Name)
            .Select(item => new ProjectDto(item.ProjectId, item.Name, item.Description, item.Instructions,
                item.DeveloperProjects.Count, item.SoftwareRequirements.Count, item.Repositories.Count))
            .ToListAsync();

    public async Task<ProjectDetailDto> GetDetailAsync(int projectId)
    {
        await RequireAccessAsync(projectId);
        var project = await _projects.Query()
            .Include(item => item.Repositories)
            .Include(item => item.SoftwareRequirements)
            .Include(item => item.EnvironmentVariables)
            .AsSplitQuery()
            .FirstAsync(item => item.ProjectId == projectId);

        var developers = _currentUser.IsAdmin
            ? await _assignments.Query()
                .Where(item => item.ProjectId == projectId)
                .OrderBy(item => item.Developer.EmployeeCode)
                .Select(item => new AssignedDeveloperDto(item.DeveloperId, item.Developer.FullName, item.Developer.User.Email,
                    item.Developer.OnboardingStatus, item.AssignedOn))
                .ToListAsync()
            : new List<AssignedDeveloperDto>();

        return new ProjectDetailDto(project.ProjectId, project.Name, project.Description, project.Instructions,
            project.Repositories.OrderBy(item => item.Name).Select(ToDto).ToList(),
            project.SoftwareRequirements.OrderBy(item => item.SoftwareName).Select(RequirementService.ToDto).ToList(),
            developers,
            project.EnvironmentVariables.OrderBy(item => item.Name, StringComparer.Ordinal)
                .Select(item => _environmentVariables.ToDto(item, includeValue: _currentUser.IsAdmin)).ToList(),
            project.Revision,
            FolderOf(project),
            _currentUser.IsAdmin
                ? await _changes.ProjectConflictsAsync(projectId)
                : await _changes.ConflictsAsync(await _currentUser.RequireDeveloperIdAsync(), projectId));
    }

    public static string FolderOf(Project project) =>
        string.IsNullOrEmpty(project.FolderName) ? InputRules.ToFolderName(project.Name) : project.FolderName;

    public async Task<ProjectDetailDto> CreateAsync(SaveProjectRequest request)
    {
        var project = new Project();
        await ApplyAsync(project, request);
        project.FolderName = await NewFolderAsync(project.Name);
        _projects.Add(project);
        await _projects.SaveAsync();
        return await GetDetailAsync(project.ProjectId);
    }

    /// <summary>A folder used by an archived project may still hold that project's files, so it gets a suffix.</summary>
    private async Task<string> NewFolderAsync(string name)
    {
        var taken = (await _projects.Query().Select(item => item.FolderName).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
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
        var project = await RequireAccessAsync(projectId);
        var revision = Revisions.Next(project.Revision, request.Revision, "project");
        await ApplyAsync(project, request);
        project.Revision = revision;
        await _projects.SaveAsync();
        return await GetDetailAsync(projectId);
    }

    /// <summary>Projects with onboarding history are archived so approvals and logs stay intact.</summary>
    public async Task<string> DeleteAsync(int projectId)
    {
        var project = await RequireAccessAsync(projectId);
        var assigned = await _assignments.Query().Where(item => item.ProjectId == projectId).Select(item => item.DeveloperId).ToListAsync();
        foreach (var developerId in assigned)
        {
            await _notifications.ProjectRemovedAsync(developerId, project.Name, archived: true);
        }

        if (!await _plans.Query().AnyAsync(item => item.ProjectId == projectId))
        {
            _projects.Remove(project);
            await _projects.SaveAsync();
            await RefreshProgressAsync(assigned);
            return "Project deleted.";
        }

        project.IsArchived = true;
        await _environmentVariables.RemoveAllAsync(projectId);
        var openTasks = await _tasks.Query()
            .Where(item => item.Plan.ProjectId == projectId && TaskStates.Open.Contains(item.Status) && item.Status != TaskStates.Running)
            .ToListAsync();
        openTasks.ForEach(item => item.Skip("The project was archived."));
        _assignments.RemoveRange(await _assignments.Query().Where(item => item.ProjectId == projectId).ToListAsync());
        await _projects.SaveAsync();
        await RefreshProgressAsync(assigned);
        return "Project has onboarding history, so it was archived and its open tasks were skipped.";
    }

    private async Task RefreshProgressAsync(IEnumerable<int> developerIds)
    {
        foreach (var developerId in developerIds)
        {
            await _progress.RefreshAsync(developerId);
        }
    }

    public async Task<List<string>> AssignAsync(int projectId, int developerId)
    {
        var project = await RequireAccessAsync(projectId);
        if (!await _developers.Query().AnyAsync(item => item.DeveloperId == developerId && item.User.IsActive))
        {
            throw AppException.NotFound("Active developer was not found.");
        }

        if (await _assignments.Query().AnyAsync(item => item.ProjectId == projectId && item.DeveloperId == developerId))
        {
            throw AppException.Conflict("Developer is already assigned to this project.");
        }

        _assignments.Add(new DeveloperProject { ProjectId = projectId, DeveloperId = developerId });
        await _notifications.ProjectAssignedAsync(developerId, project);
        await _assignments.SaveAsync();
        await _progress.RefreshAsync(developerId);
        return await _changes.ConflictsAsync(developerId, projectId);
    }

    public async Task UnassignAsync(int projectId, int developerId)
    {
        var link = await _assignments.Query().Include(item => item.Project)
                .FirstOrDefaultAsync(item => item.ProjectId == projectId && item.DeveloperId == developerId)
            ?? throw AppException.NotFound("Assignment was not found.");
        await _notifications.ProjectRemovedAsync(developerId, link.Project.Name);
        _assignments.Remove(link);

        var openTasks = await _tasks.Query()
            .Where(item => item.Plan.ProjectId == projectId && item.Plan.DeveloperId == developerId
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();
        openTasks.ForEach(item => item.Skip("The developer was removed from the project."));
        await _assignments.SaveAsync();
        await _progress.RefreshAsync(developerId);
    }

    public async Task<RepositoryDto> AddRepositoryAsync(int projectId, SaveRepositoryRequest request)
    {
        await RequireAccessAsync(projectId);
        var repository = new Entities.Repository { ProjectId = projectId };
        Apply(repository, request);
        await EnsureOwnFolderAsync(repository);
        _repositories.Add(repository);

        // An .env file planned for the bare project folder now belongs inside the repository.
        var projectFolderTasks = await _tasks.Query()
            .Where(item => item.Plan.ProjectId == projectId && item.RepositoryId == null && item.ActionType == TaskActions.WriteEnvFile
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();
        projectFolderTasks.ForEach(item => item.Skip("A repository was added, so the .env file now belongs inside it."));
        await _changes.MarkOutdatedAsync(projectId, $"Repository {repository.Name} was added.");
        await _repositories.SaveAsync();
        await _changes.RefreshProgressAsync(projectId);
        return ToDto(repository);
    }

    public async Task<RepositoryDto> UpdateRepositoryAsync(int repositoryId, SaveRepositoryRequest request)
    {
        var repository = await FindRepositoryAsync(repositoryId);
        var revision = Revisions.Next(repository.Revision, request.Revision, "repository");
        var before = ToDto(repository);
        Apply(repository, request);
        if (ToDto(repository) == before)
        {
            return before;
        }

        await EnsureOwnFolderAsync(repository);
        repository.Revision = revision;
        var folderChanged = !string.Equals(InputRules.ToFolderName(before.Name), InputRules.ToFolderName(repository.Name), StringComparison.OrdinalIgnoreCase);
        var targetChanged = folderChanged || before.Url != repository.Url || before.Branch != repository.Branch;
        if (targetChanged)
        {
            await SkipRepositoryTasksAsync(repositoryId, "The repository was changed.");
            await _changes.MarkOutdatedAsync(repository.ProjectId, $"Repository {repository.Name} was changed.");
        }
        else if (before.DependencyType != repository.DependencyType || before.WorkingFolder != repository.WorkingFolder)
        {
            await SkipRepositoryTasksAsync(repositoryId, "The repository's dependency settings were changed.", TaskActions.InstallDependencies);
            await _changes.MarkOutdatedAsync(repository.ProjectId, $"Repository {repository.Name} was changed.");
        }

        await _repositories.SaveAsync();
        await _changes.RefreshProgressAsync(repository.ProjectId);
        return ToDto(repository);
    }

    public async Task DeleteRepositoryAsync(int repositoryId)
    {
        var repository = await FindRepositoryAsync(repositoryId);
        _repositories.Remove(repository);
        await SkipRepositoryTasksAsync(repositoryId, "The repository was removed.");
        await _changes.MarkOutdatedAsync(repository.ProjectId, $"Repository {repository.Name} was removed.");
        await _repositories.SaveAsync();
        await _changes.RefreshProgressAsync(repository.ProjectId);
    }

    private async Task<Entities.Repository> FindRepositoryAsync(int repositoryId) =>
        await _repositories.Query().FirstOrDefaultAsync(item => item.RepositoryId == repositoryId && !item.Project.IsArchived)
        ?? throw AppException.NotFound("Repository was not found.");

    /// <summary>Open tasks that point at an old repository URL must not run. A new plan is required.</summary>
    private async Task SkipRepositoryTasksAsync(int repositoryId, string note, string? action = null)
    {
        var tasks = await _tasks.Query()
            .Where(item => item.RepositoryId == repositoryId
                && (action == null || item.ActionType == action)
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();
        foreach (var task in tasks)
        {
            task.Skip(note);
            var planTasks = await _tasks.Query().Where(item => item.PlanId == task.PlanId).ToListAsync();
            TaskMapper.SkipDependents(task, planTasks);
        }
    }

    private async Task ApplyAsync(Project project, SaveProjectRequest request)
    {
        var name = request.Name.Trim();
        if (await _projects.Query().AnyAsync(item => item.Name == name && !item.IsArchived && item.ProjectId != project.ProjectId))
        {
            throw AppException.Taken("name", "A project with this name already exists.");
        }

        var otherNames = await _projects.Query()
            .Where(item => !item.IsArchived && item.ProjectId != project.ProjectId)
            .Select(item => item.Name)
            .ToListAsync();
        EnsureFolderIsFree(name, otherNames, "project");

        project.Name = name;
        project.Description = request.Description?.Trim() ?? string.Empty;
        project.Instructions = request.Instructions?.Trim() ?? string.Empty;
    }

    private async Task EnsureOwnFolderAsync(Entities.Repository repository)
    {
        var others = await _repositories.Query()
            .Where(item => item.ProjectId == repository.ProjectId && item.RepositoryId != repository.RepositoryId)
            .Select(item => new { item.Name, item.Url, item.Branch })
            .ToListAsync();
        EnsureFolderIsFree(repository.Name, others.Select(item => item.Name), "repository in this project");

        var identity = InputRules.RepositoryIdentity(repository.Url);
        var duplicate = others.FirstOrDefault(item => item.Branch == repository.Branch && InputRules.RepositoryIdentity(item.Url) == identity);
        if (duplicate is not null)
        {
            throw AppException.Taken("url", $"This repository and branch are already added as \"{duplicate.Name}\".");
        }
    }

    /// <summary>"web app" and "web-app" would be cloned into the same folder.</summary>
    private static void EnsureFolderIsFree(string name, IEnumerable<string> otherNames, string kind)
    {
        var folder = InputRules.ToFolderName(name);
        if (otherNames.Any(other => string.Equals(InputRules.ToFolderName(other), folder, StringComparison.OrdinalIgnoreCase)))
        {
            throw AppException.Taken("name", $"Another {kind} already uses the folder name \"{folder}\". Choose a different name.");
        }
    }

    private static void Apply(Entities.Repository repository, SaveRepositoryRequest request)
    {
        var url = request.Url.Trim();
        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        var dependencyType = string.IsNullOrWhiteSpace(request.DependencyType) ? DependencyTypes.None : request.DependencyType;

        var workingFolder = InputRules.NormalizeSubfolder(request.WorkingFolder);

        if (!InputRules.IsValidRepositoryUrl(url))
        {
            throw AppException.Invalid("url", "Repository URL must be an https:// or git@host:path URL without credentials.");
        }

        if (!InputRules.IsValidBranch(branch))
        {
            throw AppException.Invalid("branch", "Enter a valid branch name, such as main or release/1.0.");
        }

        if (!DependencyTypes.All.Contains(dependencyType))
        {
            throw AppException.Invalid("dependencyType", "Dependency type must be None, Npm or DotNet.");
        }

        if (!InputRules.IsValidSubfolder(workingFolder))
        {
            throw AppException.Invalid("workingFolder", "Enter a folder inside the repository, such as src/web.");
        }

        repository.Name = request.Name.Trim();
        repository.Url = url;
        repository.Branch = branch;
        repository.DependencyType = dependencyType;
        repository.WorkingFolder = dependencyType == DependencyTypes.None ? string.Empty : workingFolder;
    }

    private static RepositoryDto ToDto(Entities.Repository item) =>
        new(item.RepositoryId, item.ProjectId, item.Name, item.Url, item.Branch, item.DependencyType, item.WorkingFolder, item.Revision);
}
