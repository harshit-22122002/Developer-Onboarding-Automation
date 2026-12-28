using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Manages setup templates and copies their requirements into projects.</summary>
public class TemplateService
{
    private readonly IRepository<SetupTemplate> _templates;
    private readonly IRepository<TemplateRequirement> _templateRequirements;
    private readonly IRepository<ProjectRequirement> _requirements;
    private readonly ProjectAccess _access;
    private readonly ProjectChangeService _changes;

    public TemplateService(IRepository<SetupTemplate> templates, IRepository<TemplateRequirement> templateRequirements,
        IRepository<ProjectRequirement> requirements, ProjectAccess access, ProjectChangeService changes)
    {
        _templates = templates;
        _templateRequirements = templateRequirements;
        _requirements = requirements;
        _access = access;
        _changes = changes;
    }

    public async Task<List<SetupTemplateDto>> GetAllAsync() =>
        (await _templates.Query().AsNoTracking().Include(template => template.Requirements).OrderBy(template => template.Name).ToListAsync())
            .Select(ToDto).ToList();

    public async Task<SetupTemplateDto> CreateAsync(SaveTemplateRequest request)
    {
        var template = new SetupTemplate();
        await ApplyDetailsAsync(template, request);
        template.Requirements = await ReadRequirementsAsync(request);
        _templates.Add(template);
        await _templates.SaveAsync();
        return ToDto(template);
    }

    public async Task<SetupTemplateDto> UpdateAsync(int templateId, SaveTemplateRequest request)
    {
        var template = await FindAsync(templateId);
        var revision = Revisions.Next(template.Revision, request.Revision, "template");
        await ApplyDetailsAsync(template, request);
        ReplaceRequirements(template, await ReadRequirementsAsync(request));
        template.Revision = revision;
        await _templates.SaveAsync();
        return ToDto(template);
    }

    public async Task DeleteAsync(int templateId)
    {
        var template = await FindAsync(templateId);
        _templateRequirements.RemoveRange(template.Requirements);
        _templates.Remove(template);
        await _templates.SaveAsync();
    }

    /// <summary>Requirements for a project that is being created.</summary>
    public async Task<List<ProjectRequirement>> CopyForNewProjectAsync(int templateId)
    {
        var template = await _templates.Query().AsNoTracking().Include(item => item.Requirements)
            .FirstOrDefaultAsync(item => item.SetupTemplateId == templateId)
            ?? throw AppException.Invalid("templateId", "That template no longer exists. Choose another one.");
        return CopyChecked(template.Requirements, "templateId");
    }

    /// <summary>Adds the template's requirements. Requirements the project already has for the same item are kept.</summary>
    public async Task<ApplyTemplateResult> ApplyAsync(int projectId, int templateId)
    {
        await _access.RequireAsync(projectId);
        var template = await FindAsync(templateId);
        var existing = (await _requirements.Query().Where(item => item.ProjectId == projectId).Select(item => item.SoftwareKey).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var checkedRequirements = CopyChecked(template.Requirements, "templateId");
        var added = checkedRequirements.Where(item => !existing.Contains(item.SoftwareKey)).ToList();
        var skipped = checkedRequirements.Where(item => existing.Contains(item.SoftwareKey)).Select(item => item.SoftwareName).Order().ToList();
        if (added.Count == 0)
        {
            return new ApplyTemplateResult(0, skipped);
        }

        added.ForEach(item =>
        {
            item.ProjectId = projectId;
            _requirements.Add(item);
        });
        await _changes.MarkOutdatedAsync(projectId, $"Requirements from the {template.Name} template were added.");
        await _requirements.SaveAsync();
        await _changes.RefreshProgressAsync(projectId);
        return new ApplyTemplateResult(added.Count, skipped);
    }

    private async Task ApplyDetailsAsync(SetupTemplate template, SaveTemplateRequest request)
    {
        var name = request.Name.Trim();
        if (await _templates.Query().AnyAsync(other => other.Name == name && other.SetupTemplateId != template.SetupTemplateId))
        {
            throw AppException.Taken("name", "A template with this name already exists.");
        }

        template.Name = name;
        template.Description = request.Description?.Trim() ?? string.Empty;
    }

    private async Task<List<TemplateRequirement>> ReadRequirementsAsync(SaveTemplateRequest request)
    {
        var requirements = request.FromProjectId is { } projectId
            ? await CopyFromProjectAsync(projectId)
            : (request.Requirements ?? new()).Select(Validate).ToList();
        if (requirements.Count == 0)
        {
            throw AppException.Invalid("requirements", "Add at least one requirement to the template.");
        }

        var duplicate = requirements.GroupBy(item => item.SoftwareKey).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw AppException.Invalid("requirements", $"{duplicate.First().SoftwareName} is listed more than once.");
        }

        return requirements;
    }

    private async Task<List<TemplateRequirement>> CopyFromProjectAsync(int projectId)
    {
        await _access.RequireAsync(projectId);
        var source = await _requirements.Query().AsNoTracking().Where(item => item.ProjectId == projectId).ToListAsync();
        return CopyChecked(source.Select(item => TemplateRequirement.From(item)).ToList(), "fromProjectId")
            .Select(TemplateRequirement.From)
            .ToList();
    }

    private static TemplateRequirement Validate(SaveRequirementRequest? request)
    {
        if (request is null)
        {
            throw AppException.Invalid("requirements", "A requirement is missing.");
        }

        var requirement = new ProjectRequirement();
        try
        {
            RequirementRules.Apply(requirement, request);
        }
        catch (AppException ex)
        {
            throw AppException.Invalid("requirements", ex.Message);
        }

        return TemplateRequirement.From(requirement);
    }

    /// <summary>Re-checks stored rows against the current catalog and refreshes names and approved sources.</summary>
    private static List<ProjectRequirement> CopyChecked(IEnumerable<TemplateRequirement> rows, string field)
    {
        var copied = new List<ProjectRequirement>();
        var invalid = new List<string>();
        foreach (var row in rows)
        {
            var requirement = new ProjectRequirement();
            try
            {
                RequirementRules.Apply(requirement, RequirementRules.ToRequest(row.Category, row.SoftwareKey, row.RequiredVersion, row.VersionRule));
                copied.Add(requirement);
            }
            catch (AppException)
            {
                invalid.Add($"{row.SoftwareName} {row.RequiredVersion}".Trim());
            }
        }

        if (invalid.Count > 0)
        {
            throw AppException.Invalid(field,
                $"These requirements are no longer valid: {string.Join(", ", invalid)}. Update them, then try again.");
        }

        return copied;
    }

    private void ReplaceRequirements(SetupTemplate template, List<TemplateRequirement> next)
    {
        var wanted = next.ToDictionary(item => item.SoftwareKey);
        foreach (var current in template.Requirements.ToList())
        {
            if (!wanted.Remove(current.SoftwareKey, out var replacement))
            {
                template.Requirements.Remove(current);
                _templateRequirements.Remove(current);
                continue;
            }

            current.Category = replacement.Category;
            current.SoftwareName = replacement.SoftwareName;
            current.RequiredVersion = replacement.RequiredVersion;
            current.VersionRule = replacement.VersionRule;
            current.ApprovedSource = replacement.ApprovedSource;
        }

        foreach (var added in wanted.Values)
        {
            template.Requirements.Add(added);
        }
    }

    private async Task<SetupTemplate> FindAsync(int templateId) =>
        await _templates.Query().Include(item => item.Requirements).FirstOrDefaultAsync(item => item.SetupTemplateId == templateId)
        ?? throw AppException.NotFound("Template was not found.");

    private static SetupTemplateDto ToDto(SetupTemplate template) =>
        new(template.SetupTemplateId, template.Name, template.Description,
            template.Requirements.OrderBy(item => item.SoftwareName)
                .Select(item => new TemplateRequirementDto(item.Category, item.SoftwareKey, item.SoftwareName, item.RequiredVersion,
                    item.VersionRule, item.ApprovedSource))
                .ToList(),
            template.Revision, template.CreatedAt);
}
