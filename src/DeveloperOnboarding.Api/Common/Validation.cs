using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Common;

/// <summary>A stricter check than the built-in EmailAddress attribute, which accepts "a@b".
/// Keep this pattern aligned with frontend/src/validation.ts and mailer/template.mjs; tests/contact-cases.json is the shared list.</summary>
public sealed class ValidEmailAttribute : ValidationAttribute
{
    private const string Local = @"[\p{L}\p{Nd}!#$%&'*+/=?^_`{|}~-]+";
    private const string Label = @"[\p{L}\p{Nd}]([\p{L}\p{Nd}-]*[\p{L}\p{Nd}])?";
    private static readonly Regex Pattern = new($@"^{Local}(\.{Local})*@{Label}(\.{Label})+\z", RegexOptions.Compiled);

    public ValidEmailAttribute() => ErrorMessage = "Enter a valid email address, such as name@company.com.";

    public static bool IsValidAddress(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        return Pattern.IsMatch(value) && value.IndexOf('@') <= 64;
    }

    public override bool IsValid(object? value) => value is not string text || text.Length == 0 || IsValidAddress(text);
}

/// <summary>Rejects control characters in single-line text.</summary>
public sealed class SingleLineAttribute : ValidationAttribute
{
    public SingleLineAttribute() => ErrorMessage = "{0} cannot contain line breaks or control characters.";

    public override bool IsValid(object? value) => value is not string text || !text.Any(char.IsControl);

    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, ValidationResponses.Label(name));
}

/// <summary>A person's name: letters, with spaces, apostrophes, hyphens and full stops between them.</summary>
public sealed class PersonNameAttribute : ValidationAttribute
{
    private static readonly Regex Pattern = new(@"^[\p{L}\p{M}][\p{L}\p{M} .'’-]*\z", RegexOptions.Compiled);

    public PersonNameAttribute() => ErrorMessage = "{0} can contain only letters, spaces, apostrophes, hyphens and full stops.";

    public override bool IsValid(object? value) =>
        value is not string text || string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl) || Pattern.IsMatch(text.Trim());

    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, ValidationResponses.Label(name));
}

/// <summary>Requires at least one letter or digit, so a value cannot be only punctuation.</summary>
public sealed class MeaningfulTextAttribute : ValidationAttribute
{
    private static readonly Regex Pattern = new(@"[\p{L}\p{Nd}]", RegexOptions.Compiled);

    public MeaningfulTextAttribute() => ErrorMessage = "{0} must include at least one letter or number.";

    public override bool IsValid(object? value) =>
        value is not string text || string.IsNullOrWhiteSpace(text) || Pattern.IsMatch(text);

    public override string FormatErrorMessage(string name) => string.Format(ErrorMessageString, ValidationResponses.Label(name));
}

public static class ValidationResponses
{
    /// <summary>Returns model validation failures in the same shape as other API errors.</summary>
    public static IActionResult Create(ActionContext context)
    {
        var failed = context.ModelState.Where(entry => entry.Value is { Errors.Count: > 0 }).ToList();
        var unreadable = failed.Any(entry => entry.Key.StartsWith('$') || entry.Key.Length == 0);
        // A body that could not be read also leaves the action parameter empty; that second error adds nothing.
        var parameters = context.ActionDescriptor.Parameters.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = failed
            .Where(entry => !(unreadable && parameters.Contains(entry.Key)))
            .GroupBy(entry => FieldName(entry.Key))
            .ToDictionary(group => group.Key, group => group
                .SelectMany(entry => entry.Value!.Errors.Select(error =>
                    entry.Key.StartsWith('$') || entry.Key.Length == 0 || string.IsNullOrWhiteSpace(error.ErrorMessage) || error.Exception is not null
                        ? group.Key == "request" ? "The request could not be read. Check the values and try again." : $"Check the value for {Label(group.Key).ToLowerInvariant()}."
                        : error.ErrorMessage))
                .Distinct()
                .ToArray());

        var message = errors.Values.SelectMany(list => list).FirstOrDefault() ?? "Check the entered values.";
        return new BadRequestObjectResult(new { message, errors, traceId = context.HttpContext.TraceIdentifier });
    }

    /// <summary>Turns a property name such as "JobTitle" into "Job title".</summary>
    public static string Label(string name)
    {
        var last = name.Split('.').Last();
        var words = Regex.Replace(last, "(?<=[a-z0-9])(?=[A-Z])", " ").ToLowerInvariant();
        return words.Length == 0 ? "This field" : char.ToUpperInvariant(words[0]) + words[1..];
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
