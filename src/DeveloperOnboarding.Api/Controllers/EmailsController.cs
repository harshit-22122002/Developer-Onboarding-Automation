using System.Text.Json;
using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Controllers;

public record EmailDto(int EmailId, string Kind, string Recipient, string Subject, string Status, int Attempts, string? LastError,
    DateTime CreatedAt, DateTime? SentAt, DateTime? NextAttemptAt, EmailContent? Content);

/// <summary>Lets administrators inspect notification emails and retry failed ones.</summary>
[ApiController]
[Authorize(Roles = RoleNames.Admin)]
[Route("api/emails")]
public class EmailsController : ControllerBase
{
    private readonly IRepository<EmailNotification> _emails;

    public EmailsController(IRepository<EmailNotification> emails)
    {
        _emails = emails;
    }

    [HttpGet]
    public async Task<ActionResult<List<EmailDto>>> GetAll([FromQuery] string? status)
    {
        var query = _emails.Query().AsNoTracking();
        if (!string.IsNullOrEmpty(status))
        {
            if (status is not (EmailNotification.Pending or EmailNotification.Sent or EmailNotification.Previewed or EmailNotification.Failed))
            {
                throw AppException.Invalid("status", "Unknown email status. Use Pending, Sent, Previewed or Failed.");
            }

            query = query.Where(item => item.Status == status);
        }

        var rows = await query.OrderByDescending(item => item.EmailNotificationId).Take(200).ToListAsync();
        return Ok(rows.Select(ToDto).ToList());
    }

    [HttpPost("{id:int}/retry")]
    public async Task<ActionResult<EmailDto>> Retry(int id)
    {
        var email = await _emails.Query().FirstOrDefaultAsync(item => item.EmailNotificationId == id)
            ?? throw AppException.NotFound("Email was not found.");
        if (email.Status != EmailNotification.Failed)
        {
            throw AppException.Conflict("Only failed emails can be retried.");
        }

        email.Status = EmailNotification.Pending;
        email.Attempts = 0;
        email.LastError = null;
        email.NextAttemptAt = DateTime.UtcNow;
        await _emails.SaveAsync();
        return Ok(ToDto(email));
    }

    private static EmailDto ToDto(EmailNotification item) => new(item.EmailNotificationId, item.Kind, item.Recipient, item.Subject,
        item.Status, item.Attempts, item.LastError, item.CreatedAt, item.SentAt,
        item.Status == EmailNotification.Pending ? item.NextAttemptAt : null,
        JsonSerializer.Deserialize<EmailContent>(item.Content, NotificationService.Json));
}
