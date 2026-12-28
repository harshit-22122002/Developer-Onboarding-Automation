using System.Security.Cryptography;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

public class EnvironmentVariableService
{
    private readonly IRepository<EnvironmentVariable> _variables;
    private readonly IRepository<Project> _projects;
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly IDataProtector _protector;

    public EnvironmentVariableService(
        IRepository<EnvironmentVariable> variables,
        IRepository<Project> projects,
        IRepository<OnboardingTask> tasks,
        IDataProtectionProvider protection)
    {
        _variables = variables;
        _projects = projects;
        _tasks = tasks;
        _protector = protection.CreateProtector("DeveloperOnboarding.EnvironmentVariables");
    }

    public async Task<EnvironmentVariableDto> AddAsync(int projectId, SaveEnvironmentVariableRequest request)
    {
        if (!await _projects.Query().AnyAsync(item => item.ProjectId == projectId && !item.IsArchived))
        {
            throw AppException.NotFound("Project was not found.");
        }

        if (await _variables.Query().CountAsync(item => item.ProjectId == projectId) >= InputRules.MaxEnvironmentVariables)
        {
            throw AppException.BadRequest($"A project can have at most {InputRules.MaxEnvironmentVariables} environment variables.");
        }

        var variable = new EnvironmentVariable { ProjectId = projectId };
        await ApplyAsync(variable, request);
        _variables.Add(variable);
        await SkipOpenTasksAsync(projectId);
        await _variables.SaveAsync();
        return ToDto(variable, includeValue: true);
    }

    public async Task<EnvironmentVariableDto> UpdateAsync(int variableId, SaveEnvironmentVariableRequest request)
    {
        var variable = await FindAsync(variableId);
        await ApplyAsync(variable, request);
        await SkipOpenTasksAsync(variable.ProjectId);
        await _variables.SaveAsync();
        return ToDto(variable, includeValue: true);
    }

    public async Task DeleteAsync(int variableId)
    {
        var variable = await FindAsync(variableId);
        await SkipOpenTasksAsync(variable.ProjectId);
        _variables.Remove(variable);
        await _variables.SaveAsync();
    }

    public async Task RemoveAllAsync(int projectId) =>
        _variables.RemoveRange(await _variables.Query().Where(item => item.ProjectId == projectId).ToListAsync());

    public EnvironmentVariableDto ToDto(EnvironmentVariable variable, bool includeValue)
    {
        string? value = null;
        if (includeValue)
        {
            try
            {
                value = _protector.Unprotect(variable.ProtectedValue);
            }
            catch (CryptographicException)
            {
                // Left empty so an administrator can still open the project and enter the value again.
            }
        }

        return new(variable.EnvironmentVariableId, variable.ProjectId, variable.Name, value);
    }

    /// <summary>Decrypted values for the Local Agent, or null when one of them cannot be read.</summary>
    public List<EnvVariable>? Reveal(IEnumerable<EnvironmentVariable> variables)
    {
        try
        {
            return variables.OrderBy(item => item.Name, StringComparer.Ordinal)
                .Select(item => new EnvVariable(item.Name, _protector.Unprotect(item.ProtectedValue)))
                .ToList();
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Identifies a set of variables without exposing their values.</summary>
    public static string Fingerprint(IEnumerable<EnvironmentVariable> variables) =>
        SecretHasher.Hash(string.Join('\n', variables
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .Select(item => $"{item.Name}={item.ProtectedValue}")));

    private async Task ApplyAsync(EnvironmentVariable variable, SaveEnvironmentVariableRequest request)
    {
        var name = request.Name.Trim();
        if (!InputRules.IsValidEnvironmentName(name))
        {
            throw AppException.BadRequest("Use letters, digits and underscores for the variable name, and do not start it with a digit.");
        }

        if (!InputRules.IsValidEnvironmentValue(request.Value))
        {
            throw AppException.BadRequest("Enter a value on a single line.");
        }

        var taken = await _variables.Query().AnyAsync(item =>
            item.ProjectId == variable.ProjectId && item.Name == name && item.EnvironmentVariableId != variable.EnvironmentVariableId);
        if (taken)
        {
            throw AppException.Conflict($"{name} is already defined for this project.");
        }

        variable.Name = name;
        variable.ProtectedValue = _protector.Protect(request.Value);
    }

    /// <summary>Open .env tasks were built from the old values, so a new plan is required.</summary>
    private async Task SkipOpenTasksAsync(int projectId)
    {
        var open = await _tasks.Query()
            .Where(item => item.Plan.ProjectId == projectId && item.ActionType == TaskActions.WriteEnvFile
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();
        open.ForEach(item => item.Status = TaskStates.Skipped);
    }

    private async Task<EnvironmentVariable> FindAsync(int variableId) =>
        await _variables.Query().FirstOrDefaultAsync(item => item.EnvironmentVariableId == variableId && !item.Project.IsArchived)
        ?? throw AppException.NotFound("Environment variable was not found.");
}
