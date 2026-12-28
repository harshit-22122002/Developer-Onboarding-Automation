using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Common;

/// <summary>A stricter check than the built-in EmailAddress attribute, which accepts "a@b".</summary>
public sealed class ValidEmailAttribute : ValidationAttribute
{
    private static readonly Regex Pattern = new(@"^[^@\s]+@[^@\s.]+(\.[^@\s.]+)+\z", RegexOptions.Compiled);

    public ValidEmailAttribute() => ErrorMessage = "Enter a valid email address, such as name@company.com.";

    public override bool IsValid(object? value) => value is not string text || text.Length == 0 || Pattern.IsMatch(text.Trim());
}

/// <summary>Rejects control characters in single-line text.</summary>
public sealed class SingleLineAttribute : ValidationAttribute
{
    public SingleLineAttribute() => ErrorMessage = "{0} cannot contain line breaks or control characters.";

    public override bool IsValid(object? value) => value is not string text || !text.Any(char.IsControl);
}

public static class ValidationResponses
{
    /// <summary>Returns model validation failures in the same shape as other API errors.</summary>
    public static IActionResult Create(ActionContext context)
    {
        var errors = context.ModelState
            .Where(entry => entry.Value is { Errors.Count: > 0 })
            .GroupBy(entry => FieldName(entry.Key))
            .ToDictionary(group => group.Key, group => group
                .SelectMany(entry => entry.Value!.Errors.Select(error =>
                    entry.Key.StartsWith('$') || string.IsNullOrWhiteSpace(error.ErrorMessage) || error.Exception is not null
                        ? "Enter a valid value."
                        : error.ErrorMessage))
                .Distinct()
                .ToArray());

        var message = errors.Values.SelectMany(list => list).FirstOrDefault() ?? "Check the entered values.";
        return new BadRequestObjectResult(new { message, errors });
    }

    private static string FieldName(string key)
    {
        var name = key.StartsWith("$.", StringComparison.Ordinal) ? key[2..] : key;
        return name.Length == 0 || name == "$" ? "request" : JsonNamingPolicy.CamelCase.ConvertName(name);
    }
}

public static class Revisions
{
    /// <summary>Refuses an edit made from an older copy and moves the stored revision on.</summary>
    public static int Next(int current, int? expected, string what)
    {
        if (expected is not null && expected != current)
        {
            throw AppException.Conflict($"Someone else changed this {what} while you were editing. Reload to see the latest version.");
        }

        return current + 1;
    }
}
