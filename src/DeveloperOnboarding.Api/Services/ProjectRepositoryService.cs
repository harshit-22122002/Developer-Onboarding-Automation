using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Manages the Git repositories that belong to a project.</summary>
public class ProjectRepositoryService
{
    private readonly IRepository<Repository> _repositories;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly ProjectAccess _access;
    private readonly ProjectChangeService _changes;

    public ProjectRepositoryService(IRepository<Repository> repositories, IRepository<OnboardingTask> tasks, ProjectAccess access,
        ProjectChangeService changes)
    {
        _repositories = repositories;
        _tasks = tasks;
        _access = access;
        _changes = changes;
    }

    public static RepositoryDto ToDto(Repository repository) =>
        new(repository.RepositoryId, repository.ProjectId, repository.Name, repository.Url, repository.Branch,
            repository.DependencyType, repository.WorkingFolder, repository.Revision, repository.IsPrivate);

    public async Task<RepositoryDto> AddAsync(int projectId, SaveRepositoryRequest request)
    {
        await _access.RequireAsync(projectId);
        var repository = new Repository { ProjectId = projectId };
        Apply(repository, request);
        await EnsureUniqueAsync(repository);
        _repositories.Add(repository);

        // An .env file planned for the bare project folder now belongs inside the repository.
        var projectFolderTasks = await _tasks.Query()
            .Where(task => task.Plan.ProjectId == projectId && task.RepositoryId == null && task.ActionType == TaskActions.WriteEnvFile
                && (task.Status == TaskStates.AwaitingApproval || task.Status == TaskStates.Approved))
            .ToListAsync();
        projectFolderTasks.ForEach(task => task.Skip("A repository was added, so the .env file now belongs inside it."));
        await _changes.MarkOutdatedAsync(projectId, $"Repository {repository.Name} was added.");
        await SaveAsync(projectId);
        return ToDto(repository);
    }

    public async Task<RepositoryDto> UpdateAsync(int repositoryId, SaveRepositoryRequest request)
    {
        var repository = await FindAsync(repositoryId);
        var revision = Revisions.Next(repository.Revision, request.Revision, "repository");
        var before = ToDto(repository);
        Apply(repository, request);
        if (ToDto(repository) == before)
        {
            return before;
        }

        await EnsureUniqueAsync(repository);
        repository.Revision = revision;
        await InvalidateTasksAsync(before, repository);
        await SaveAsync(repository.ProjectId);
        return ToDto(repository);
    }

    public async Task DeleteAsync(int repositoryId)
    {
        var repository = await FindAsync(repositoryId);
        _repositories.Remove(repository);
        await SkipTasksAsync(repositoryId, "The repository was removed.");
        await _changes.MarkOutdatedAsync(repository.ProjectId, $"Repository {repository.Name} was removed.");
        await SaveAsync(repository.ProjectId);
    }

    private async Task SaveAsync(int projectId)
    {
        await _repositories.SaveAsync();
        await SkipUnusedGitSetupAsync(projectId);
        await _changes.RefreshProgressAsync(projectId);
    }

    private async Task SkipUnusedGitSetupAsync(int projectId)
    {
        var privateUrls = await _repositories.Query()
            .Where(repository => repository.ProjectId == projectId && repository.IsPrivate)
            .Select(repository => repository.Url)
            .ToListAsync();
        var needsIdentity = privateUrls.Count > 0;
        var needsKey = privateUrls.Any(InputRules.IsSshRepository);
        if (needsIdentity && needsKey)
        {
            return;
        }

        var tasks = await _tasks.Query()
            .Where(task => task.Plan.ProjectId == projectId
                && (task.Status == TaskStates.AwaitingApproval || task.Status == TaskStates.Approved)
                && ((!needsIdentity && task.ActionType == TaskActions.SetGitIdentity)
                    || (!needsKey && task.ActionType == TaskActions.CreateSshKey)))
            .ToListAsync();
        if (tasks.Count > 0)
        {
            tasks.ForEach(task => task.Skip("No private repository needs this Git setup any more."));
            await _tasks.SaveAsync();
        }
    }

    private async Task InvalidateTasksAsync(RepositoryDto before, Repository repository)
    {
        var folderChanged = !string.Equals(InputRules.ToFolderName(before.Name), InputRules.ToFolderName(repository.Name),
            StringComparison.OrdinalIgnoreCase);
        var targetChanged = folderChanged || before.Url != repository.Url || before.Branch != repository.Branch;
        var dependenciesChanged = before.DependencyType != repository.DependencyType || before.WorkingFolder != repository.WorkingFolder;
        var accessChanged = before.IsPrivate != repository.IsPrivate;
        if (!targetChanged && !dependenciesChanged && !accessChanged)
        {
            return;
        }

        if (targetChanged)
        {
            await SkipTasksAsync(repository.RepositoryId, "The repository was changed.");
        }
        else if (accessChanged)
        {
            await SkipTasksAsync(repository.RepositoryId, "The repository's access setting was changed.");
        }
        else
        {
            await SkipTasksAsync(repository.RepositoryId, "The repository's dependency settings were changed.", TaskActions.InstallDependencies);
        }

        await _changes.MarkOutdatedAsync(repository.ProjectId, $"Repository {repository.Name} was changed.");
    }

    private async Task<Repository> FindAsync(int repositoryId) =>
        await _repositories.Query().FirstOrDefaultAsync(repository => repository.RepositoryId == repositoryId && !repository.Project.IsArchived)
        ?? throw AppException.NotFound("Repository was not found.");

    /// <summary>Open tasks that point at an old repository URL must not run. A new plan is required.</summary>
    private async Task SkipTasksAsync(int repositoryId, string note, string? action = null)
    {
        var tasks = await _tasks.Query()
            .Include(task => task.Plan).ThenInclude(plan => plan.Tasks)
            .Where(task => task.RepositoryId == repositoryId
                && (action == null || task.ActionType == action)
                && (task.Status == TaskStates.AwaitingApproval || task.Status == TaskStates.Approved))
            .ToListAsync();
        foreach (var task in tasks)
        {
            task.Skip(note);
            TaskDependencies.SkipDependents(task, task.Plan);
        }
    }

    private async Task EnsureUniqueAsync(Repository repository)
    {
        var others = await _repositories.Query()
            .Where(other => other.ProjectId == repository.ProjectId && other.RepositoryId != repository.RepositoryId)
            .Select(other => new { other.Name, other.Url, other.Branch })
            .ToListAsync();
        FolderNameRules.EnsureFree(repository.Name, others.Select(other => other.Name), "repository in this project");

        var identity = InputRules.RepositoryIdentity(repository.Url);
        var duplicate = others.FirstOrDefault(other => other.Branch == repository.Branch && InputRules.RepositoryIdentity(other.Url) == identity);
        if (duplicate is not null)
        {
            throw AppException.Taken("url", $"This repository and branch are already added as \"{duplicate.Name}\".");
        }
    }

    private static void Apply(Repository repository, SaveRepositoryRequest request)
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
            throw AppException.Invalid("dependencyType", "Choose a dependency type from the list.");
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
        repository.IsPrivate = request.IsPrivate;
    }
}
