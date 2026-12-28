namespace DeveloperOnboarding.Api.Services.Notifications;

public class EmailOptions
{
    /// <summary>Turns off queueing and delivery of notification emails.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Whether this API instance delivers queued emails in the background.</summary>
    public bool Dispatch { get; set; } = true;

    /// <summary>Address of the dashboard, used for links in emails.</summary>
    public string AppUrl { get; set; } = string.Empty;

    /// <summary>Address of the Nodemailer service. In Development an empty value starts a local one.</summary>
    public string MailerUrl { get; set; } = string.Empty;

    /// <summary>Shared secret for the Nodemailer service. Set with user secrets or Email__MailerToken.</summary>
    public string MailerToken { get; set; } = string.Empty;

    public int PollSeconds { get; set; } = 3;
    public int MaxAttempts { get; set; } = 6;
    public int RetentionDays { get; set; } = 90;

    /// <summary>Whether emails with links back to the dashboard can be sent.</summary>
    public bool CanSendLinks => Enabled && AppUrl.Length > 0;
}

public record EmailDetail(string Label, string Value);

public record EmailAction(string Label, string Url);

public record EmailContent(string? Name, string Heading, List<string> Paragraphs, List<EmailDetail> Details, EmailAction? Action, string? Footer = null);

public static class EmailKinds
{
    public const string Welcome = "Welcome";
    public const string Registration = "Registration";
    public const string NewDeveloper = "NewDeveloper";
    public const string ManagerNotice = "ManagerNotice";
    public const string ProjectAssigned = "ProjectAssigned";
    public const string ProjectRemoved = "ProjectRemoved";
    public const string PasswordChanged = "PasswordChanged";
    public const string PasswordReset = "PasswordReset";
    public const string EmailChanged = "EmailChanged";
    public const string AccountDeactivated = "AccountDeactivated";
    public const string AccountReactivated = "AccountReactivated";
    public const string AccountLocked = "AccountLocked";
    public const string DevicePaired = "DevicePaired";
    public const string DeviceDisconnected = "DeviceDisconnected";
    public const string PlanOutdated = "PlanOutdated";
    public const string TaskFailed = "TaskFailed";
    public const string OnboardingCompleted = "OnboardingCompleted";
    public const string PasswordResetLink = "PasswordResetLink";
    public const string EmailVerification = "EmailVerification";
    public const string Invitation = "Invitation";
    public const string RotateSecrets = "RotateSecrets";
    public const string ComplianceIssue = "ComplianceIssue";
    public const string OnboardingOverdue = "OnboardingOverdue";
}
