using System.Text.RegularExpressions;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>Restricts file access to the onboarding workspace folder.</summary>
public class Workspace
{
    private static readonly Regex FolderName = new(@"^[A-Za-z0-9_-]{1,60}\z", RegexOptions.Compiled);
    private readonly string _root;

    public Workspace(string root)
    {
        _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
    }

    public static bool IsValidFolderName(string? name) =>
        name is not null && FolderName.IsMatch(name) && !DeveloperOnboarding.Shared.InputRules.IsReservedWindowsName(name);

    /// <summary>A folder inside a cloned repository. Links along the way are refused.</summary>
    public static string ResolveSubfolder(string repository, string? subfolder)
    {
        if (string.IsNullOrEmpty(subfolder))
        {
            return repository;
        }

        if (!DeveloperOnboarding.Shared.InputRules.IsValidSubfolder(subfolder))
        {
            throw new InvalidOperationException("Invalid working folder.");
        }

        var current = repository;
        foreach (var segment in subfolder.Split('/'))
        {
            current = Path.Combine(current, segment);
            var directory = new DirectoryInfo(current);
            if (directory.LinkTarget is not null || (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                throw new InvalidOperationException($"{current} is a link and will not be used.");
            }
        }

        return current;
    }

    public string Resolve(string? projectFolder, string? repositoryFolder)
    {
        if (!IsValidFolderName(projectFolder) || !IsValidFolderName(repositoryFolder))
        {
            throw new InvalidOperationException("Invalid project or repository folder name.");
        }

        var project = Path.Combine(_root, projectFolder!);
        var repository = Path.Combine(project, repositoryFolder!);

        // A junction or symbolic link inside the workspace could point anywhere on the disk.
        foreach (var path in new[] { project, repository })
        {
            if (Directory.Exists(path) && new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidOperationException($"{path} is a link and will not be used.");
            }
        }

        return repository;
    }

    public string ResolveProject(string? projectFolder)
    {
        if (!IsValidFolderName(projectFolder))
        {
            throw new InvalidOperationException("Invalid project folder name.");
        }

        var project = Path.Combine(_root, projectFolder!);
        if (Directory.Exists(project) && new DirectoryInfo(project).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidOperationException($"{project} is a link and will not be used.");
        }

        return project;
    }
}
