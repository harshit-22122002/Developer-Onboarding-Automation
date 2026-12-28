using System.Globalization;
using System.Text.RegularExpressions;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Validates and applies a developer's employment details.</summary>
public static class DeveloperProfile
{
    private const int MinPhoneDigits = 7;
    private const int MaxPhoneDigits = 15;
    private const int EarliestStartYear = 1970;
    private static readonly Regex PhonePattern = new(@"^\+?(\([0-9]+\)|[0-9])([ -]?(\([0-9]+\)|[0-9]))*\z", RegexOptions.Compiled);

    public static void EnsureComplete(CreateDeveloperRequest request)
    {
        Require(request.JobTitle, "jobTitle", "Enter a job title.");
        Require(request.Department, "department", "Enter a department.");
        Require(request.EmploymentType, "employmentType", "Choose an employment type.");
        Require(request.StartDate, "startDate", "Choose a start date.");
    }

    /// <summary>Older accounts may lack these details, but details that were filled in cannot be cleared.</summary>
    public static void EnsureKept(Developer developer, UpdateDeveloperRequest request)
    {
        KeepFilled(developer.FullName, request.FullName, "fullName", "Enter the developer's full name.");
        KeepFilled(developer.JobTitle, request.JobTitle, "jobTitle", "Enter a job title.");
        KeepFilled(developer.Department, request.Department, "department", "Enter a department.");
        KeepFilled(developer.EmploymentType, request.EmploymentType, "employmentType", "Choose an employment type.");
        if (developer.StartDate is not null && request.StartDate is not null)
        {
            Require(request.StartDate, "startDate", "Choose a start date.");
        }
    }

    public static void Apply(Developer developer, DeveloperProfileRequest request, string email, bool creating = true)
    {
        if (request.PhoneNumber?.Trim() is { } phone)
        {
            developer.PhoneNumber = creating || phone != developer.PhoneNumber ? ValidatePhone(phone) : phone;
        }

        if (request.EmploymentType?.Trim() is { } type)
        {
            developer.EmploymentType = creating || type != developer.EmploymentType ? ValidateEmploymentType(type) : type;
        }

        if (request.StartDate?.Trim() is { } start)
        {
            developer.StartDate = ParseStartDate(start, developer.StartDate);
        }

        developer.JobTitle = AssignText(developer.JobTitle, request.JobTitle, "jobTitle", "Job title", creating, meaningful: true);
        developer.Department = AssignText(developer.Department, request.Department, "department", "Department", creating, meaningful: true);
        developer.Team = AssignText(developer.Team, request.Team, "team", "Team", creating, meaningful: true);
        developer.Location = AssignText(developer.Location, request.Location, "location", "Location", creating, meaningful: true);
        developer.ManagerName = AssignText(developer.ManagerName, request.ManagerName, "managerName", "Manager name", creating, meaningful: false);
        if (request.ManagerEmail?.Trim() is { } managerEmail)
        {
            managerEmail = managerEmail.ToLowerInvariant();
            if (managerEmail.Length > 0 && (creating || managerEmail != developer.ManagerEmail)
                && !ValidEmailAttribute.IsValidAddress(managerEmail))
            {
                throw AppException.Invalid("managerEmail", "Enter a valid email address, such as name@company.com.");
            }

            developer.ManagerEmail = managerEmail;
        }

        if (developer.ManagerEmail == email)
        {
            throw AppException.Invalid("managerEmail", "The manager's email must be different from the developer's email.");
        }
    }

    private static string ValidatePhone(string phone)
    {
        var digits = phone.Count(char.IsAsciiDigit);
        if (phone.Length > 0 && (!PhonePattern.IsMatch(phone) || digits is < MinPhoneDigits or > MaxPhoneDigits))
        {
            throw AppException.Invalid("phoneNumber", "Enter a valid phone number with 7 to 15 digits, such as +91 98765 43210.");
        }

        return phone;
    }

    private static string ValidateEmploymentType(string type)
    {
        if (type.Length > 0 && !DeveloperProfileRequest.EmploymentTypes.Contains(type))
        {
            throw AppException.Invalid("employmentType", "Choose Full-time, Part-time, Contract or Intern.");
        }

        return type;
    }

    private static DateOnly? ParseStartDate(string start, DateOnly? current)
    {
        if (start.Length == 0)
        {
            return null;
        }

        if (!DateOnly.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw AppException.Invalid("startDate", "Enter a valid start date.");
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (date != current && (date.Year < EarliestStartYear || date > today.AddYears(1)))
        {
            throw AppException.Invalid("startDate", "Start date must be from 1 January 1970 up to one year from today.");
        }

        return date;
    }

    private static string AssignText(string current, string? requested, string field, string label, bool creating, bool meaningful)
    {
        if (requested is null)
        {
            return current;
        }

        var value = requested.Trim();
        if (value.Length > 0 && (creating || value != current))
        {
            if (meaningful && !System.Text.RegularExpressions.Regex.IsMatch(value, @"[\p{L}\p{Nd}]"))
            {
                throw AppException.Invalid(field, $"{label} must include at least one letter or number.");
            }

            if (!meaningful && !new PersonNameAttribute().IsValid(value))
            {
                throw AppException.Invalid(field, $"{label} can contain only letters, spaces, apostrophes, hyphens and full stops.");
            }
        }

        return value;
    }

    private static void Require(string? value, string field, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw AppException.Invalid(field, message);
        }
    }

    private static void KeepFilled(string current, string? requested, string field, string message)
    {
        if (current.Length > 0 && requested is not null)
        {
            Require(requested, field, message);
        }
    }
}
