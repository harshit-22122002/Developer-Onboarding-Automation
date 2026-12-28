using System.ComponentModel.DataAnnotations;

namespace DeveloperOnboarding.Api.DTOs;

public record PairingCodeResponse(string Code, DateTime ExpiresAt);

public record DeviceDto(
    int DeviceId,
    int DeveloperId,
    string DeveloperEmail,
    string MachineName,
    string OperatingSystem,
    string Status,
    DateTime RegisteredAt,
    DateTime? LastHeartbeat,
    string? AgentVersion,
    bool ScanRequested,
    DateTime? LastScanAt);

public record DisconnectDeviceRequest([Required] int DeviceId);

public record InstalledSoftwareDto(string Key, string Name, string Version, string Status);

public record ScanDto(int ScanId, int DeviceId, DateTime ScannedAt, string MachineName, string OsInfo, List<InstalledSoftwareDto> Software);

public record ScanSummaryDto(int ScanId, DateTime ScannedAt, string OsInfo, int SoftwareCount);

public record AnalysisItem(
    string SoftwareKey,
    string Software,
    string RequiredVersion,
    string VersionRule,
    string? InstalledVersion,
    string Status,
    string Recommendation);

public record EnvironmentAnalysis(int DeviceId, int ProjectId, int ScanId, string Summary, int ActionsRequired, string Source, List<AnalysisItem> Items);

public record AnalyzeEnvironmentRequest([Required] int DeviceId, [Required] int ProjectId);

public record AnalyzeErrorRequest([Required] int TaskId);

public record ErrorAnalysisDto(int TaskId, string PossibleCause, List<string> SuggestedSteps, string Source);

public record ApprovalDto(int ApprovalId, string Decision, DateTime DecidedAt, string? Comment, bool MatchesCurrentParameters);

public record ExecutionLogDto(
    int LogId,
    int TaskId,
    int DeviceId,
    string Result,
    string Output,
    string? Error,
    int? ExitCode,
    DateTime StartedAt,
    DateTime? CompletedAt,
    string? PossibleCause,
    List<string> SuggestedSteps,
    string? AnalysisSource);

public record TaskDto(
    int TaskId,
    int PlanId,
    int Sequence,
    string ActionType,
    string Title,
    string Description,
    string Reason,
    string? SoftwareKey,
    string? CurrentVersion,
    string? TargetVersion,
    string Status,
    string? BlockedReason,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    int ProjectId,
    string ProjectName,
    int DeveloperId,
    string DeveloperEmail,
    int DeviceId,
    string MachineName);

public record TaskDetailDto(TaskDto Task, string? RepositoryUrl, List<ApprovalDto> Approvals, List<ExecutionLogDto> Logs);

public record DecisionRequest([StringLength(500)] string? Comment);

public class BulkDecisionRequest
{
    [Required, MinLength(1), MaxLength(100)]
    public List<int> TaskIds { get; set; } = new();

    [Required, RegularExpression("Approved|Rejected")]
    public string Decision { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Comment { get; set; }
}

public record BulkDecisionResult(int Updated, List<string> Skipped);

public record GeneratePlanRequest([Required] int DeviceId, [Required] int ProjectId);

public record PlanDto(
    int PlanId,
    int ProjectId,
    string ProjectName,
    int DeveloperId,
    string DeveloperEmail,
    int DeviceId,
    string MachineName,
    string Summary,
    string Source,
    string Status,
    DateTime CreatedAt,
    List<TaskDto> Tasks);

public record ProjectProgressDto(int ProjectId, string Name, int Developers, int CompletedTasks, int TotalTasks);

public record ActivityDto(DateTime At, string Type, string Message, string? DeveloperEmail, int? TaskId, string? Result = null);

public record AdminDashboardDto(
    int TotalDevelopers,
    int TotalProjects,
    int ConnectedDevices,
    int PendingOnboarding,
    int CompletedTasks,
    int FailedTasks,
    List<DeveloperDto> Onboarding,
    List<ActivityDto> RecentActivity,
    List<ProjectProgressDto> ProjectProgress);

public record DeveloperDashboardDto(
    string EmployeeCode,
    string OnboardingStatus,
    int AssignedProjects,
    int ConnectedDevices,
    int AwaitingApproval,
    int CompletedTasks,
    int FailedTasks,
    int TotalTasks,
    List<ActivityDto> RecentActivity);
