using DeveloperOnboarding.Api.Entities;

namespace DeveloperOnboarding.Api.Security;

/// <summary>How long each one-time account link stays usable. Email and UI text are built from these values.</summary>
public static class AccountLinkLifetimes
{
    public static readonly TimeSpan PasswordReset = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan EmailVerification = TimeSpan.FromHours(24);
    public static readonly TimeSpan Invitation = TimeSpan.FromDays(7);

    public static TimeSpan Of(string purpose) => purpose switch
    {
        AccountToken.PasswordReset => PasswordReset,
        AccountToken.EmailVerification => EmailVerification,
        _ => Invitation
    };

    public static string Describe(TimeSpan lifetime) =>
        lifetime.TotalDays >= 1 && lifetime.TotalHours % 24 == 0 ? Plural((int)lifetime.TotalDays, "day")
        : lifetime.TotalHours >= 1 && lifetime.TotalMinutes % 60 == 0 ? Plural((int)lifetime.TotalHours, "hour")
        : Plural(Math.Max(1, (int)Math.Round(lifetime.TotalMinutes)), "minute");

    private static string Plural(int count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";
}
