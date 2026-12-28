namespace DeveloperOnboarding.Api.Common;

/// <summary>Time limits and thresholds, configurable under the "Onboarding" settings section.</summary>
public class OnboardingPolicy
{
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int ScanMaxAgeHours { get; set; } = 24;
    public int ScanRequestTimeoutMinutes { get; set; } = 5;
    public int ApprovalLifetimeHours { get; set; } = 24;

    public TimeSpan Lockout => TimeSpan.FromMinutes(Math.Max(1, LockoutMinutes));
    public TimeSpan ScanMaxAge => TimeSpan.FromHours(Math.Max(1, ScanMaxAgeHours));
    public TimeSpan ScanRequestTimeout => TimeSpan.FromMinutes(Math.Max(1, ScanRequestTimeoutMinutes));
    public TimeSpan ApprovalLifetime => TimeSpan.FromHours(Math.Max(1, ApprovalLifetimeHours));
}
