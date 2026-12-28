using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Execution;

/// <summary>Creates or updates the .env file of a workspace folder.</summary>
public static class EnvFile
{
    private const long MaxExistingBytes = 1024 * 1024;
    private static readonly Regex Entry = new(@"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$", RegexOptions.Compiled);
    private static readonly Regex PlainValue = new(@"^[A-Za-z0-9_./:@%+,=-]+\z", RegexOptions.Compiled);
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static string Write(string directory, IReadOnlyList<EnvVariable> variables)
    {
        var path = Path.Combine(directory, ".env");
        EnsureRegularFile(path);
        RefuseTrackedEnv(directory);

        var pending = variables.ToDictionary(item => item.Name, item => item.Value, StringComparer.Ordinal);
        var lines = new List<string>();
        if (File.Exists(path))
        {
            if (new FileInfo(path).Length > MaxExistingBytes)
            {
                throw new InvalidOperationException($"{path} is too large to update.");
            }

            foreach (var entry in ReadEntries(File.ReadAllLines(path)))
            {
                if (entry.Name is not null && variables.Any(item => item.Name == entry.Name))
                {
                    // Replace the first occurrence, including a quoted value that spans several lines.
                    if (pending.Remove(entry.Name, out var value))
                    {
                        lines.Add(Format(entry.Name, value));
                    }

                    continue;
                }

                lines.AddRange(entry.Lines);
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

    internal static string Format(string name, string value)
    {
        if (PlainValue.IsMatch(value))
        {
            return $"{name}={value}";
        }

        // Most .env readers do not unescape \\ or \" inside quotes, so pick a quote the value does not contain.
        if (!value.Contains('\''))
        {
            return $"{name}='{value}'";
        }

        if (!value.Contains('"'))
        {
            return $"{name}=\"{value}\"";
        }

        if (!value.Contains('`'))
        {
            return $"{name}=`{value}`";
        }

        throw new InvalidOperationException($"{name} contains quotes that cannot be written safely to a .env file.");
    }

    private static List<EnvEntry> ReadEntries(string[] source)
    {
        var entries = new List<EnvEntry>();
        for (var index = 0; index < source.Length; index++)
        {
            var match = Entry.Match(source[index]);
            if (!match.Success)
            {
                entries.Add(new EnvEntry(null, [source[index]]));
                continue;
            }

            var lines = new List<string> { source[index] };
            var rest = match.Groups[2].Value.TrimStart();
            if (rest.Length > 0 && rest[0] is '\'' or '"' or '`')
            {
                var quote = rest[0];
                while (!ClosesQuote(string.Join('\n', lines), quote) && index + 1 < source.Length)
                {
                    index++;
                    lines.Add(source[index]);
                }
            }

            entries.Add(new EnvEntry(match.Groups[1].Value, lines));
        }

        return entries;
    }

    private static bool ClosesQuote(string text, char quote)
    {
        var start = text.IndexOf(quote);
        return start >= 0 && text.IndexOf(quote, start + 1) >= 0;
    }

    /// <summary>A tracked .env would commit secrets on the next git commit, so the write is refused.</summary>
    private static void RefuseTrackedEnv(string directory)
    {
        var git = Path.Combine(directory, ".git");
        if (!Directory.Exists(git) && !File.Exists(git))
        {
            return;
        }

        try
        {
            var start = new ProcessStartInfo("git", "ls-files --error-unmatch -- .env")
            {
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(start);
            if (process is null)
            {
                return;
            }

            process.WaitForExit(5000);
            if (process.ExitCode == 0)
            {
                throw new InvalidOperationException(".env is tracked by Git in this repository, so secrets would be committed. Ask an administrator to remove it from version control.");
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception)
        {
            // A missing Git install or a placeholder .git folder is not proof that the file is tracked.
        }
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

    private sealed record EnvEntry(string? Name, List<string> Lines);
}
