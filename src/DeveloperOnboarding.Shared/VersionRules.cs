using System.Text.RegularExpressions;

namespace DeveloperOnboarding.Shared;

/// <summary>
/// Version requirements: "Minimum" (installed &gt;= required), "Exact" (installed starts with the
/// required parts, e.g. 20.x accepts any 20) and "Latest" (any installed version is accepted).
/// </summary>
public static class VersionRules
{
    public const string Minimum = "Minimum";
    public const string Exact = "Exact";
    public const string Latest = "Latest";

    public static readonly string[] All = { Minimum, Exact, Latest };

    // A wildcard may only end the version: "8.x" is valid and "8.x.2" is not.
    private static readonly Regex RequiredPattern = new(@"^\d{1,4}(\.\d{1,6}){0,3}\z|^\d{1,4}(\.\d{1,6}){0,2}\.x\z", RegexOptions.Compiled);
    private static readonly Regex NumberPattern = new(@"\d+(\.\d+){0,3}", RegexOptions.Compiled);

    public static bool IsValidRequirement(string? version, string? rule)
    {
        if (rule == Latest)
        {
            return true;
        }

        return (rule == Minimum || rule == Exact) && version is not null && RequiredPattern.IsMatch(version);
    }

    /// <summary>Returns the first dotted number found in command output, e.g. "git version 2.45.1.windows.1" gives 2.45.1.</summary>
    public static string? ExtractVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = NumberPattern.Match(text);
        return match.Success ? match.Value : null;
    }

    public static int? Major(string? version)
    {
        var parts = Parts(version);
        return parts.Count > 0 ? parts[0] : null;
    }

    /// <summary>Picks the highest installed version by comparing every dotted part, so 3.12 beats 3.11.</summary>
    public static string? BestInstalled(IEnumerable<string> versions) =>
        versions
            .Where(version => Parts(version).Count > 0)
            .OrderByDescending(version => version, Comparer<string>.Create(Compare))
            .FirstOrDefault();

    public static int Compare(string? left, string? right)
    {
        var actual = Parts(left);
        var required = Parts(right);
        var length = Math.Max(actual.Count, required.Count);
        for (var index = 0; index < length; index++)
        {
            var leftPart = index < actual.Count ? actual[index] : 0;
            var rightPart = index < required.Count ? required[index] : 0;
            if (leftPart != rightPart)
            {
                return leftPart.CompareTo(rightPart);
            }
        }

        return 0;
    }

    public static bool IsSatisfied(string? installed, string requiredVersion, string rule)
    {
        var actual = Parts(installed);
        if (actual.Count == 0)
        {
            return false;
        }

        if (rule == Latest)
        {
            return true;
        }

        var required = Parts(requiredVersion);
        if (required.Count == 0)
        {
            return false;
        }

        for (var index = 0; index < required.Count; index++)
        {
            var value = index < actual.Count ? actual[index] : 0;
            if (rule == Exact && value != required[index])
            {
                return false;
            }

            if (rule == Minimum && value != required[index])
            {
                return value > required[index];
            }
        }

        return true;
    }

    /// <summary>True when the installed version is higher than the required one, e.g. 22.1 against 20.x.</summary>
    public static bool IsNewer(string? installed, string requiredVersion)
    {
        var actual = Parts(installed);
        var required = Parts(requiredVersion);
        for (var index = 0; index < required.Count && index < actual.Count; index++)
        {
            if (actual[index] != required[index])
            {
                return actual[index] > required[index];
            }
        }

        return false;
    }

    /// <summary>False when no single installed version can satisfy both requirements.</summary>
    public static bool AreCompatible(string versionA, string ruleA, string versionB, string ruleB)
    {
        if (ruleA == Latest || ruleB == Latest)
        {
            return true;
        }

        if (ruleA == Minimum && ruleB == Minimum)
        {
            return true;
        }

        if (ruleA == Minimum)
        {
            (versionA, ruleA, versionB, ruleB) = (versionB, ruleB, versionA, ruleA);
        }

        // versionA is now an Exact requirement.
        var exact = Parts(versionA);
        var other = Parts(versionB);
        var shared = Math.Min(exact.Count, other.Count);
        for (var index = 0; index < shared; index++)
        {
            if (exact[index] != other[index])
            {
                return ruleB == Minimum && exact[index] > other[index];
            }
        }

        return true;
    }

    private static List<int> Parts(string? version)
    {
        var parts = new List<int>();
        if (string.IsNullOrWhiteSpace(version))
        {
            return parts;
        }

        foreach (var part in version.Trim().Split('.'))
        {
            if (!int.TryParse(part, out var number))
            {
                break;
            }

            parts.Add(number);
        }

        return parts;
    }
}
