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
    private readonly ProjectChangeService _changes;
    private readonly AuditService _audit;
    private readonly IDataProtector _protector;

    public EnvironmentVariableService(
        IRepository<EnvironmentVariable> variables,
        IRepository<Project> projects,
        IRepository<OnboardingTask> tasks,
        ProjectChangeService changes,
        AuditService audit,
        IDataProtectionProvider protection)
    {
        _variables = variables;
        _projects = projects;
        _tasks = tasks;
        _changes = changes;
        _audit = audit;
        _protector = protection.CreateProtector("DeveloperOnboarding.EnvironmentVariables");
    }

    public async Task<EnvironmentVariableDto> AddAsync(int projectId, SaveEnvironmentVariableRequest request)
    {
        await EnsureProjectAsync(projectId);
        if (await _variables.Query().CountAsync(item => item.ProjectId == projectId) >= InputRules.MaxEnvironmentVariables)
        {
            throw AppException.BadRequest($"A project can have at most {InputRules.MaxEnvironmentVariables} environment variables.");
        }

        var variable = new EnvironmentVariable { ProjectId = projectId };
        await ApplyAsync(variable, request);
        _variables.Add(variable);
        await SaveChangeAsync(projectId);
        return ToDtoWithValue(variable);
    }

    public async Task<EnvironmentVariableDto> UpdateAsync(int variableId, SaveEnvironmentVariableRequest request)
    {
        var variable = await FindAsync(variableId);
        var revision = Revisions.Next(variable.Revision, request.Revision, "environment variable");
        if (IsUnchanged(variable, request.Name.Trim(), request.Value))
        {
            return ToDtoWithValue(variable);
        }

        await ApplyAsync(variable, request);
        variable.Revision = revision;
        await SaveChangeAsync(variable.ProjectId);
        return ToDtoWithValue(variable);
    }

    /// <summary>Creates or updates every variable in one save, so a bad entry leaves nothing half imported.</summary>
    public async Task<List<EnvironmentVariableDto>> ImportAsync(int projectId, ImportEnvironmentVariablesRequest request)
    {
        await EnsureProjectAsync(projectId);
        var incoming = new Dictionary<string, (string Name, string Value)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in request.Variables)
        {
            if (entry is null)
            {
                throw AppException.Invalid("variables", "Each imported entry needs a name and a value.");
            }

            var name = entry.Name.Trim();
            Validate(name, entry.Value, "variables");
            if (!incoming.TryAdd(name, (name, entry.Value)))
            {
                throw AppException.Invalid("variables", $"{name} appears more than once.");
            }
        }

        var existing = (await _variables.Query().Where(item => item.ProjectId == projectId).ToListAsync())
            .ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        if (existing.Count + incoming.Keys.Count(key => !existing.ContainsKey(key)) > InputRules.MaxEnvironmentVariables)
        {
            throw AppException.Invalid("variables", $"A project can have at most {InputRules.MaxEnvironmentVariables} environment variables.");
        }

        var changed = false;
        var result = new List<EnvironmentVariable>();
        foreach (var (name, value) in incoming.Values)
        {
            if (existing.TryGetValue(name, out var variable))
            {
                if (!IsUnchanged(variable, name, value))
                {
                    ApplyValue(variable, name, value);
                    variable.Revision++;
                    changed = true;
                }
            }
            else
            {
                variable = new EnvironmentVariable { ProjectId = projectId, Name = name, ProtectedValue = _protector.Protect(value) };
                _variables.Add(variable);
                changed = true;
            }

            result.Add(variable);
        }

        if (changed)
        {
            await SaveChangeAsync(projectId);
        }

        return result.Select(item => ToDtoWithValue(item)).ToList();
    }

    public async Task DeleteAsync(int variableId)
    {
        var variable = await FindAsync(variableId);
        _variables.Remove(variable);
        await SaveChangeAsync(variable.ProjectId);
    }

    public async Task RemoveAllAsync(int projectId) =>
        _variables.RemoveRange(await _variables.Query().Where(item => item.ProjectId == projectId).ToListAsync());

    public static EnvironmentVariableDto ToDto(EnvironmentVariable variable) =>
        new(variable.EnvironmentVariableId, variable.ProjectId, variable.Name, null, variable.Revision);

    public async Task<EnvironmentVariableDto> RevealAsync(int variableId)
    {
        var variable = await FindAsync(variableId);
        await _audit.RecordViewAsync("Environment variable", variableId, variable.Name);
        return ToDtoWithValue(variable);
    }

    /// <summary>The name without its value, noting whether the value can still be read.</summary>
    public EnvironmentVariableDto ToMaskedDto(EnvironmentVariable variable) =>
        ToDtoWithValue(variable) with { Value = null };

    private EnvironmentVariableDto ToDtoWithValue(EnvironmentVariable variable)
    {
        try
        {
            return ToDto(variable) with { Value = _protector.Unprotect(variable.ProtectedValue) };
        }
        catch (CryptographicException)
        {
            // Left empty so an administrator can still open the project and enter the value again.
            return ToDto(variable) with { Unreadable = true };
        }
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

    private bool IsUnchanged(EnvironmentVariable variable, string name, string value) =>
        variable.Name == name && ToDtoWithValue(variable).Value == value;

    private async Task EnsureProjectAsync(int projectId)
    {
        if (!await _projects.Query().AnyAsync(item => item.ProjectId == projectId && !item.IsArchived))
        {
            throw AppException.NotFound("Project was not found.");
        }
    }

    private static void Validate(string name, string value, string? field = null)
    {
        if (!InputRules.IsValidEnvironmentName(name))
        {
            throw AppException.Invalid(field ?? "name", $"{name}: use letters, digits and underscores for the variable name, and do not start it with a digit.");
        }

        if (!InputRules.IsValidEnvironmentValue(value))
        {
            throw AppException.Invalid(field ?? "value", $"{name}: enter a value on a single line.");
        }
    }

    private async Task ApplyAsync(EnvironmentVariable variable, SaveEnvironmentVariableRequest request)
    {
        var name = request.Name.Trim();
        Validate(name, request.Value);

        var taken = await _variables.Query().AnyAsync(item =>
            item.ProjectId == variable.ProjectId && item.Name == name && item.EnvironmentVariableId != variable.EnvironmentVariableId);
        if (taken)
        {
            throw AppException.Taken("name", $"{name} is already defined for this project.");
        }

        ApplyValue(variable, name, request.Value);
    }

    private void ApplyValue(EnvironmentVariable variable, string name, string value)
    {
        variable.Name = name;
        if (variable.EnvironmentVariableId == 0 || ToDtoWithValue(variable).Value != value)
        {
            variable.ProtectedValue = _protector.Protect(value);
        }
    }

    /// <summary>Open .env tasks were built from the old values, so a new plan is required.</summary>
    private async Task SaveChangeAsync(int projectId)
    {
        var open = await _tasks.Query()
            .Where(item => item.Plan.ProjectId == projectId && item.ActionType == TaskActions.WriteEnvFile
                && (item.Status == TaskStates.AwaitingApproval || item.Status == TaskStates.Approved))
            .ToListAsync();
        open.ForEach(item => item.Skip("The project's environment variables changed."));
        await _changes.MarkOutdatedAsync(projectId, "The project's environment variables changed.");
        await _variables.SaveAsync();
        await _changes.RefreshProgressAsync(projectId);
    }

    private async Task<EnvironmentVariable> FindAsync(int variableId) =>
        await _variables.Query().FirstOrDefaultAsync(item => item.EnvironmentVariableId == variableId && !item.Project.IsArchived)
        ?? throw AppException.NotFound("Environment variable was not found.");
}
