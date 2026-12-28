using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Checks a requirement against the approved catalog and writes the normalized values.</summary>
public static class RequirementRules
{
    public static void Apply(ProjectRequirement requirement, SaveRequirementRequest request)
    {
        var category = string.IsNullOrWhiteSpace(request.Category) ? ProjectRequirement.SoftwareCategory : request.Category;
        if (category == ProjectRequirement.SettingCategory)
        {
            var setting = SoftwareCatalog.FindSetting(request.SoftwareKey)
                ?? throw AppException.Invalid("softwareKey", "Setting is not on the approved list.");
            requirement.Category = category;
            requirement.SoftwareKey = setting.Key;
            requirement.SoftwareName = setting.Name;
            requirement.RequiredVersion = "Enabled";
            requirement.VersionRule = VersionRules.Latest;
            requirement.ApprovedSource = "Built-in agent setting";
            return;
        }

        if (category != ProjectRequirement.SoftwareCategory)
        {
            throw AppException.Invalid("category", "Category must be Software or Setting.");
        }

        var software = SoftwareCatalog.FindSoftware(request.SoftwareKey)
            ?? throw AppException.Invalid("softwareKey", "Software is not on the approved catalog.");
        var rule = string.IsNullOrWhiteSpace(request.VersionRule) ? VersionRules.Minimum : request.VersionRule;
        if (!VersionRules.All.Contains(rule))
        {
            throw AppException.Invalid("versionRule", "Version rule must be Minimum, Exact or Latest.");
        }

        var version = rule == VersionRules.Latest ? "Latest approved" : request.RequiredVersion?.Trim();
        if (!VersionRules.IsValidRequirement(version, rule))
        {
            throw AppException.Invalid("requiredVersion", "Enter a version such as 20.x or 8.0. A wildcard x can only be the last part.");
        }

        if (rule != VersionRules.Latest && software.Available is { } available && !available.Provides(version!, rule))
        {
            throw AppException.Invalid("requiredVersion",
                $"The approved installer for {software.Name} provides {available.Describe()}. Choose a version in that range.");
        }

        requirement.Category = category;
        requirement.SoftwareKey = software.Key;
        requirement.SoftwareName = software.Name;
        requirement.RequiredVersion = version!;
        requirement.VersionRule = rule;
        requirement.ApprovedSource = string.IsNullOrWhiteSpace(request.ApprovedSource) ? software.ApprovedSource : request.ApprovedSource.Trim();
    }

    public static SaveRequirementRequest ToRequest(string category, string softwareKey, string requiredVersion, string versionRule) => new()
    {
        Category = category,
        SoftwareKey = softwareKey,
        RequiredVersion = requiredVersion,
        VersionRule = versionRule
    };
}
