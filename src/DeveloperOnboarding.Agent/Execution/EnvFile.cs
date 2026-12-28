using System.Text;
using System.Text.RegularExpressions;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>Creates or updates the .env file of a workspace folder.</summary>
public static class EnvFile
{
    private const long MaxExistingBytes = 1024 * 1024;
    private static readonly Regex Entry = new(@"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=", RegexOptions.Compiled);
    private static readonly Regex PlainValue = new(@"^[A-Za-z0-9_./:@%+,=-]+\z", RegexOptions.Compiled);
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static string Write(string directory, IReadOnlyList<EnvVariable> variables)
    {
        var path = Path.Combine(directory, ".env");
        EnsureRegularFile(path);

        var pending = variables.ToDictionary(item => item.Name, item => item.Value, StringComparer.Ordinal);
        var lines = new List<string>();
        if (File.Exists(path))
        {
            if (new FileInfo(path).Length > MaxExistingBytes)
            {
                throw new InvalidOperationException($"{path} is too large to update.");
            }

            foreach (var line in File.ReadAllLines(path))
            {
                var match = Entry.Match(line);
                var name = match.Success ? match.Groups[1].Value : null;
                if (name is not null && variables.Any(item => item.Name == name))
                {
                    // Replace the first occurrence and drop later duplicates of the same variable.
                    if (pending.Remove(name, out var value))
                    {
                        lines.Add(Format(name, value));
                    }

                    continue;
                }

                lines.Add(line);
            }
        }

        lines.AddRange(variables.Where(item => pending.ContainsKey(item.Name)).Select(item => Format(item.Name, item.Value)));

        var temporary = Path.Combine(directory, $".env.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, string.Join(Environment.NewLine, lines) + Environment.NewLine, Utf8);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        ExcludeFromGit(directory);
        return path;
    }

    private static string Format(string name, string value)
    {
        if (PlainValue.IsMatch(value))
        {
            return $"{name}={value}";
        }

        if (!value.Contains('\''))
        {
            return $"{name}='{value}'";
        }

        return $"{name}=\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
    }

    /// <summary>Keeps a newly created .env out of commits without changing the repository's .gitignore.</summary>
    private static void ExcludeFromGit(string directory)
    {
        var git = new DirectoryInfo(Path.Combine(directory, ".git"));
        if (!git.Exists || git.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return;
        }

        var info = new DirectoryInfo(Path.Combine(git.FullName, "info"));
        if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return;
        }

        var exclude = Path.Combine(info.FullName, "exclude");
        EnsureRegularFile(exclude);
        var existing = File.Exists(exclude) ? File.ReadAllText(exclude) : string.Empty;
        if (existing.Split('\n').Any(line => line.Trim() is "/.env" or ".env"))
        {
            return;
        }

        info.Create();
        var separator = existing.Length > 0 && !existing.EndsWith('\n') ? "\n" : string.Empty;
        File.AppendAllText(exclude, $"{separator}/.env\n", Utf8);
    }

    private static void EnsureRegularFile(string path)
    {
        if (Directory.Exists(path))
        {
            throw new InvalidOperationException($"{path} is a folder and will not be replaced.");
        }

        var file = new FileInfo(path);
        if (file.LinkTarget is not null || (file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new InvalidOperationException($"{path} is a link and will not be used.");
        }
    }
}
