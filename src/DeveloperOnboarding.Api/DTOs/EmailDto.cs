using DeveloperOnboarding.Api.Services.Notifications;

namespace DeveloperOnboarding.Api.DTOs;

public record EmailDto(int EmailId, string Kind, string Recipient, string Subject, string Status, int Attempts, string? LastError,
    DateTime CreatedAt, DateTime? SentAt, DateTime? NextAttemptAt, EmailContent? Content);
