using System.Security.Cryptography;
using System.Text.Json;
using DeveloperOnboarding.Api.Entities;
using Microsoft.AspNetCore.DataProtection;

namespace DeveloperOnboarding.Api.Services.Notifications;

/// <summary>Keeps one-time account links encrypted in the outbox, out of reach of the email log.</summary>
public class SecretLinks
{
    private readonly IDataProtector _protector;

    public SecretLinks(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector("DeveloperOnboarding.EmailLinks");
    }

    public string Protect(EmailAction link) => _protector.Protect(JsonSerializer.Serialize(link, NotificationService.Json));

    /// <summary>Puts the link into the in-memory email. False when it can no longer be read.</summary>
    public bool Reveal(EmailNotification email)
    {
        if (email.ProtectedLink is null)
        {
            return true;
        }

        try
        {
            var link = JsonSerializer.Deserialize<EmailAction>(_protector.Unprotect(email.ProtectedLink), NotificationService.Json);
            var content = JsonSerializer.Deserialize<EmailContent>(email.Content, NotificationService.Json)!;
            email.Content = JsonSerializer.Serialize(content with { Action = link }, NotificationService.Json);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
