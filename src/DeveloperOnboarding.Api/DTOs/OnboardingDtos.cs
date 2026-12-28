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
    DateTime? LastScanAt,
    bool ScanExpired = false,
    bool ScanIsStale = false);

public record DisconnectDeviceRequest([Range(1, int.MaxValue, ErrorMessage = "Choose a device.")] int DeviceId);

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

public record EnvironmentAnalysis(int DeviceId, int ProjectId, int ScanId, string Summary, int ActionsRequired, string Source, List<AnalysisItem> Items,
    List<string>? Warnings = null);

public record AnalyzeEnvironmentRequest([Range(1, int.MaxValue, ErrorMessage = "Choose a computer.")] int DeviceId, [Range(1, int.MaxValue, ErrorMessage = "Choose a project.")] int ProjectId);

public record AnalyzeErrorRequest([Range(1, int.MaxValue, ErrorMessage = "Choose a task.")] int TaskId);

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
    string MachineName,
    string? StatusNote = null,
    bool CanOverwriteLocalValues = false);

public record TaskDetailDto(TaskDto Task, string? RepositoryUrl, List<ApprovalDto> Approvals, List<ExecutionLogDto> Logs);

public record DecisionRequest([StringLength(500, ErrorMessage = "Comment can be at most 500 characters.")] string? Comment);

public record RetryRequest(bool OverwriteLocalValues = false);

public class BulkDecisionRequest
{
    [Required(ErrorMessage = "Select at least one task."), MinLength(1, ErrorMessage = "Select at least one task."), MaxLength(100, ErrorMessage = "Select at most 100 tasks at once.")]
    public List<int> TaskIds { get; set; } = new();

    [Required(ErrorMessage = "Choose Approve or Reject."), RegularExpression("^(Approved|Rejected)$", ErrorMessage = "Decision must be Approved or Rejected.")]
    public string Decision { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Comment can be at most 500 characters.")]
    public string? Comment { get; set; }
}

public record BulkDecisionResult(int Updated, List<string> Skipped);

public record GeneratePlanRequest([Range(1, int.MaxValue, ErrorMessage = "Choose a computer.")] int DeviceId, [Range(1, int.MaxValue, ErrorMessage = "Choose a project.")] int ProjectId);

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
    List<TaskDto> Tasks,
    string? OutdatedReason = null,
    List<string>? Warnings = null);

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
    List<ActivityDto> RecentActivity,
    int OutdatedPlans = 0);
