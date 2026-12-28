using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Project and repository names must map to distinct workspace folders.</summary>
public static class FolderNameRules
{
    /// <summary>"web app" and "web-app" would be cloned into the same folder.</summary>
    public static void EnsureFree(string name, IEnumerable<string> otherNames, string kind)
    {
        var folder = InputRules.ToFolderName(name);
        if (otherNames.Any(other => string.Equals(InputRules.ToFolderName(other), folder, StringComparison.OrdinalIgnoreCase)))
        {
            throw AppException.Taken("name", $"Another {kind} already uses the folder name \"{folder}\". Choose a different name.");
        }
    }
}
