using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeveloperOnboarding.Shared;

namespace DeveloperOnboarding.Agent.Execution;

public class EnvConflictException : Exception
{
    public EnvConflictException(IEnumerable<string> names)
        : base($"The local .env file has different values for {string.Join(", ", names)}. Update them yourself, or retry and choose to overwrite the local values.")
    {
    }
}

public record EnvFileResult(string Path, IReadOnlyList<string> Removed);

/// <summary>Creates or updates the .env file of a workspace folder.</summary>
public static class EnvFile
{
    private const long MaxExistingBytes = 1024 * 1024;
    private static readonly Regex Entry = new(@"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$", RegexOptions.Compiled);
    private static readonly Regex PlainValue = new(@"^[A-Za-z0-9_./:@%+,=-]+\z", RegexOptions.Compiled);
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <param name="manifestPath">Remembers hashes of the values this agent wrote, so local edits and removals can be told apart.</param>
    public static EnvFileResult Write(string directory, IReadOnlyList<EnvVariable> variables, string manifestPath, bool overwrite,
        bool requireReadableManifest = false, bool removeEditedManaged = false)
    {
        var path = Path.Combine(directory, ".env");
        EnsureRegularFile(path);
        var managed = requireReadableManifest ? ReadRequiredManifest(manifestPath) : ReadManifest(manifestPath);

        var existing = Array.Empty<string>();
        if (File.Exists(path))
        {
            var info = new FileInfo(path);
            if (info.Length > MaxExistingBytes)
            {
                throw new AgentTaskException($"{path} is too large to update.");
            }

            if (info.IsReadOnly)
            {
                throw new AgentTaskException($"{path} is read-only. Clear the read-only attribute, then retry.");
            }

            existing = File.ReadAllLines(path);
        }
        else if (variables.Count == 0)
        {
            WriteManifest(manifestPath, new Dictionary<string, string>());
            return new EnvFileResult(path, Array.Empty<string>());
        }

        var wanted = variables.ToDictionary(item => item.Name, item => item.Value, StringComparer.OrdinalIgnoreCase);
        var conflicts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var removed = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();

        foreach (var entry in ReadEntries(existing))
        {
            if (entry.Name is null)
            {
                lines.AddRange(entry.Lines);
                continue;
            }

            var name = entry.Name;
            var local = ParseValue(ValueText(entry.Lines));
            var untouched = managed.TryGetValue(name, out var lastWritten) && lastWritten == Hash(local);

            if (wanted.TryGetValue(name, out var value))
            {
                if (local != value && !untouched)
                {
                    conflicts.Add(name);
                }

                // Replace the first occurrence, including a quoted value that spans several lines.
                if (written.Add(name))
                {
                    var canonical = variables.First(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)).Name;
                    lines.Add(Format(canonical, value));
                }

                continue;
            }

            if (managed.ContainsKey(name))
            {
                if (!untouched && !removeEditedManaged)
                {
                    if (!overwrite)
                    {
                        conflicts.Add(name);
                    }

                    // The project no longer has this name, so a local edit is kept and simply unmanaged.
                    lines.AddRange(entry.Lines);
                    continue;
                }

                removed.Add(name);
                continue;
            }

            lines.AddRange(entry.Lines);
        }

        if (conflicts.Count > 0 && !overwrite)
        {
            throw new EnvConflictException(conflicts);
        }

        lines.AddRange(variables.Where(item => !written.Contains(item.Name)).Select(item => Format(item.Name, item.Value)));

        var temporary = Path.Combine(directory, $".env.{Guid.NewGuid():N}.tmp");
        try
        {
            var content = lines.Count == 0 ? string.Empty : string.Join(Environment.NewLine, lines) + Environment.NewLine;
            File.WriteAllText(temporary, content, Utf8);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        WriteManifest(manifestPath, variables.ToDictionary(item => item.Name, item => Hash(item.Value)));
        ExcludeFromGit(directory);
        return new EnvFileResult(path, removed.ToList());
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(value)));

    private static Dictionary<string, string> ReadManifest(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(bytes);
                if (stored is not null)
                {
                    return new Dictionary<string, string>(stored, StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException)
        {
            // Without a readable record every differing value is treated as a local edit.
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> ReadRequiredManifest(string path)
    {
        if (!File.Exists(path))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(bytes)
                ?? throw new AgentTaskException("The record of written .env values could not be read. The secrets may still be on this computer.");
            return new Dictionary<string, string>(stored, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException)
        {
            throw new AgentTaskException("The record of written .env values could not be read. The secrets may still be on this computer.");
        }
    }

    private static void WriteManifest(string path, Dictionary<string, string> hashes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(hashes), null, DataProtectionScope.CurrentUser));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static string ParseValue(string raw)
    {
        var value = raw.Trim();
        if (value.Length >= 2 && value[0] is '\'' or '"' or '`' && value[^1] == value[0])
        {
            return value[1..^1];
        }

        var comment = Regex.Match(value, @"\s+#");
        return comment.Success ? value[..comment.Index] : value;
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

    private static string ValueText(List<string> lines)
    {
        var first = Entry.Match(lines[0]);
        return lines.Count == 1 ? first.Groups[2].Value : first.Groups[2].Value + '\n' + string.Join('\n', lines.Skip(1));
    }

    private static bool ClosesQuote(string text, char quote)
    {
        var start = text.IndexOf(quote);
        return start >= 0 && text.IndexOf(quote, start + 1) >= 0;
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
            throw new AgentTaskException($"{path} is a folder and will not be replaced.");
        }

        var file = new FileInfo(path);
        if (file.LinkTarget is not null || (file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new AgentTaskException($"{path} is a link and will not be used.");
        }
    }

    private sealed record EnvEntry(string? Name, List<string> Lines);
}
