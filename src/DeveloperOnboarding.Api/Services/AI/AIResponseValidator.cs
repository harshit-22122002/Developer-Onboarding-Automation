using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeveloperOnboarding.Api.Services.AI;

public record PlanNarrative(string Summary, IReadOnlyDictionary<int, (string? Description, string? Reason)> Tasks);

public record ErrorAdvice(string PossibleCause, List<string> Steps);

/// <summary>
/// Accepts only the expected shape. Text is length limited and references to tasks that the
/// backend did not create are discarded, so the model cannot introduce new operations.
/// </summary>
public static class AIResponseValidator
{
    private const int MaxSummary = 600;
    private const int MaxText = 500;
    private const int MaxSteps = 8;

    public static PlanNarrative? ParsePlan(string? json, IReadOnlyCollection<int> allowedSequences)
    {
        using var document = TryParse(json);
        if (document is null || !TryString(document.RootElement, "summary", MaxSummary, out var summary))
        {
            return null;
        }

        var tasks = new Dictionary<int, (string?, string?)>();
        if (document.RootElement.TryGetProperty("tasks", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("sequence", out var sequence)
                    || sequence.ValueKind != JsonValueKind.Number
                    || !sequence.TryGetInt32(out var number)
                    || !allowedSequences.Contains(number))
                {
                    continue;
                }

                TryString(item, "description", MaxText, out var description);
                TryString(item, "reason", MaxText, out var reason);
                tasks[number] = (description, reason);
            }
        }

        return new PlanNarrative(summary!, tasks);
    }

    public static ErrorAdvice? ParseError(string? json)
    {
        using var document = TryParse(json);
        if (document is null
            || !TryString(document.RootElement, "possibleCause", MaxText, out var cause)
            || !document.RootElement.TryGetProperty("suggestedSteps", out var steps)
            || steps.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = steps.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => Clean(item.GetString()!, MaxText))
            .Where(item => item.Length > 0)
            .Take(MaxSteps)
            .ToList();
        return list.Count == 0 ? null : new ErrorAdvice(cause!, list);
    }

    private static JsonDocument? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryString(JsonElement element, string name, int maxLength, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = Clean(property.GetString()!, maxLength);
        if (value.Length == 0)
        {
            value = null;
        }

        return value is not null;
    }

    private static string Clean(string text, int maxLength)
    {
        var cleaned = Regex.Replace(text, @"[\p{Cc}\s]+", " ").Trim();
        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }
}

/// <summary>Removes secrets and personal paths from logs before they are stored or sent to the AI.</summary>
public static class LogRedactor
{
    private static readonly (Regex Pattern, string Replacement)[] Rules =
    {
        (new Regex(@"(?i)([A-Za-z0-9_-]*(?:password|passwd|pwd|secret|token|api[_-]?key|client[_-]?secret))(""?\s*[=:]\s*""?)[^\s""',}]+"), "$1$2[redacted]"),
        (new Regex(@"(?i)\b(bearer|basic)\s+[A-Za-z0-9._~+/=-]{8,}"), "$1 [redacted]"),
        (new Regex(@"(?i)(https?://)[^/\s:@]+:[^/\s@]+@"), "$1[redacted]@"),
        (new Regex(@"\b(AIza[0-9A-Za-z_-]{20,}|AQ\.[0-9A-Za-z_-]{20,}|gh[pousr]_[0-9A-Za-z]{20,})"), "[redacted]"),
        (new Regex(@"(?i)([A-Z]:\\Users\\)[^\\\r\n""]+"), "$1<user>"),
        (new Regex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}"), "[email]")
    };

    public static string Redact(string? text, int maxLength = 8000)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = Rules.Aggregate(text, (current, rule) => rule.Pattern.Replace(current, rule.Replacement));
        return result.Length > maxLength ? result[^maxLength..] : result;
    }
}
