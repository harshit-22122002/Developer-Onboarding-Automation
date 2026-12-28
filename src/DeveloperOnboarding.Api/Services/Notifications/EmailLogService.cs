using System.Text.Json;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services.Notifications;

/// <summary>Lists notification emails and queues failed ones again.</summary>
public class EmailLogService
{
    private const int MaxEmails = 200;

    private readonly IRepository<EmailNotification> _emails;

    public EmailLogService(IRepository<EmailNotification> emails)
    {
        _emails = emails;
    }

    public async Task<List<EmailDto>> GetAllAsync(string? status)
    {
        var query = _emails.Query().AsNoTracking();
        if (!string.IsNullOrEmpty(status))
        {
            if (status is not (EmailNotification.Pending or EmailNotification.Sent or EmailNotification.Previewed or EmailNotification.Failed))
            {
                throw AppException.Invalid("status", "Unknown email status. Use Pending, Sent, Previewed or Failed.");
            }

            query = query.Where(email => email.Status == status);
        }

        var emails = await query.OrderByDescending(email => email.EmailNotificationId).Take(MaxEmails).ToListAsync();
        return emails.Select(ToDto).ToList();
    }

    public async Task<EmailDto> RetryAsync(int emailId)
    {
        var email = await _emails.Query().FirstOrDefaultAsync(item => item.EmailNotificationId == emailId)
            ?? throw AppException.NotFound("Email was not found.");
        if (email.Status != EmailNotification.Failed)
        {
            throw AppException.Conflict("Only failed emails can be retried.");
        }

        email.Requeue();
        await _emails.SaveAsync();
        return ToDto(email);
    }

    private static EmailDto ToDto(EmailNotification email) => new(email.EmailNotificationId, email.Kind, email.Recipient, email.Subject,
        email.Status, email.Attempts, email.LastError, email.CreatedAt, email.SentAt,
        email.Status == EmailNotification.Pending ? email.NextAttemptAt : null,
        JsonSerializer.Deserialize<EmailContent>(email.Content, NotificationService.Json));
}
