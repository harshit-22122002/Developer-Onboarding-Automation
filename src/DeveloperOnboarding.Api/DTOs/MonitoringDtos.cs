namespace DeveloperOnboarding.Api.DTOs;

public record DeviceCleanupDto(int DeviceId, string MachineName, string Status, int RemovedVariables, string? Note, DateTime? FinishedAt);

public record OffboardingDto(int OffboardingId, int DeveloperId, string DeveloperName, string DeveloperEmail, DateTime StartedAt,
    List<string> SecretsToRotate, DateTime? SecretsRotatedAt, string? SecretsRotatedBy, List<DeviceCleanupDto> Cleanups);

public record ComplianceDto(int DeviceId, string MachineName, int DeveloperId, string DeveloperName, string DeveloperEmail,
    DateTime? CheckedAt, List<string> Issues);

public record OverdueDto(int DeveloperId, string DeveloperName, string DeveloperEmail, string OnboardingStatus, DateTime DueAt,
    int Reminders, DateTime? LastReminderAt);

public record MonitoringDto(int ComplianceIntervalHours, int OverdueAfterDays, List<ComplianceDto> Compliance,
    List<OverdueDto> Overdue, List<OffboardingDto> Offboardings);
