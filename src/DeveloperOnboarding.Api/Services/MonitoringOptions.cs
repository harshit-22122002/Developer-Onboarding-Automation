namespace DeveloperOnboarding.Api.Services;

/// <summary>Scheduled checks, configurable under the "Monitoring" settings section.</summary>
public class MonitoringOptions
{
    public bool Enabled { get; set; } = true;
    public int CheckEveryMinutes { get; set; } = 15;
    public int ComplianceIntervalHours { get; set; } = 24;
    public int OverdueAfterDays { get; set; } = 7;
    public int ReminderEveryDays { get; set; } = 3;
    public int MaxReminders { get; set; } = 3;
}
