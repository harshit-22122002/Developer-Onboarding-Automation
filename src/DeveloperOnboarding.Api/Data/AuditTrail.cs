using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace DeveloperOnboarding.Api.Data;

public record AuditChange(string Field, string? Before, string? After);

/// <summary>Turns tracked changes of managed data into audit entries.</summary>
public static class AuditTrail
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Hidden = "(hidden)";
    private const int MaxValueLength = 200;

    private record Rule(string Type, Func<object, string> Target, string[] Fields, string[]? Secrets = null);

    private static readonly Dictionary<Type, Rule> Rules = new()
    {
        [typeof(User)] = new("Account", item => ((User)item).Email,
            [nameof(User.Email), nameof(User.IsActive), nameof(User.EmailVerified), nameof(User.InvitationPending), nameof(User.PasswordHash)],
            [nameof(User.PasswordHash)]),
        [typeof(Developer)] = new("Developer", item => ((Developer)item).EmployeeCode,
            [nameof(Developer.FullName), nameof(Developer.EmployeeCode), nameof(Developer.PhoneNumber), nameof(Developer.JobTitle),
                nameof(Developer.Department), nameof(Developer.Team), nameof(Developer.Location), nameof(Developer.EmploymentType),
                nameof(Developer.StartDate), nameof(Developer.ManagerName), nameof(Developer.ManagerEmail)]),
        [typeof(Project)] = new("Project", item => ((Project)item).Name,
            [nameof(Project.Name), nameof(Project.Description), nameof(Project.Instructions), nameof(Project.IsArchived)]),
        [typeof(DeveloperProject)] = new("Assignment", item => $"Developer {((DeveloperProject)item).DeveloperId} on project {((DeveloperProject)item).ProjectId}",
            [nameof(DeveloperProject.DeveloperId), nameof(DeveloperProject.ProjectId)]),
        [typeof(Repository)] = new("Repository", item => ((Repository)item).Name,
            [nameof(Repository.Name), nameof(Repository.Url), nameof(Repository.Branch), nameof(Repository.DependencyType), nameof(Repository.WorkingFolder),
             nameof(Repository.IsPrivate)]),
        [typeof(ProjectRequirement)] = new("Requirement", item => ((ProjectRequirement)item).SoftwareName,
            [nameof(ProjectRequirement.SoftwareName), nameof(ProjectRequirement.RequiredVersion), nameof(ProjectRequirement.VersionRule),
                nameof(ProjectRequirement.ApprovedSource)]),
        [typeof(SetupTemplate)] = new("Setup template", item => ((SetupTemplate)item).Name,
            [nameof(SetupTemplate.Name), nameof(SetupTemplate.Description)]),
        [typeof(TemplateRequirement)] = new("Template requirement", item => ((TemplateRequirement)item).SoftwareName,
            [nameof(TemplateRequirement.RequiredVersion), nameof(TemplateRequirement.VersionRule)]),
        [typeof(EnvironmentVariable)] = new("Environment variable", item => ((EnvironmentVariable)item).Name,
            [nameof(EnvironmentVariable.Name), nameof(EnvironmentVariable.ProtectedValue)], [nameof(EnvironmentVariable.ProtectedValue)]),
        [typeof(Offboarding)] = new("Offboarding", item => $"Developer {((Offboarding)item).DeveloperId}",
            [nameof(Offboarding.SecretsRotatedAt), nameof(Offboarding.SecretsRotatedBy)]),
        [typeof(Device)] = new("Device", item => ((Device)item).MachineName,
            [nameof(Device.MachineName), nameof(Device.RevokedAt)])
    };

    public static IReadOnlyCollection<string> EntityTypes => Rules.Values.Select(rule => rule.Type).Order().ToList();

    public record Pending(EntityEntry Entry, AuditEntry Audit);

    public static List<Pending> Capture(ChangeTracker tracker, HttpContext? context)
    {
        if (context is null)
        {
            return [];
        }

        tracker.DetectChanges();
        var pending = new List<Pending>();
        foreach (var entry in tracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)
                || !Rules.TryGetValue(entry.Metadata.ClrType, out var rule))
            {
                continue;
            }

            var changes = ReadChanges(entry, rule);
            if (entry.State == EntityState.Modified && changes.Count == 0)
            {
                continue;
            }

            var action = entry.State switch
            {
                EntityState.Added => AuditEntry.Created,
                EntityState.Deleted => AuditEntry.Deleted,
                _ => AuditEntry.Updated
            };
            var audit = Create(context, action, rule.Type, KeyOf(entry), rule.Target(entry.Entity));
            audit.Changes = JsonSerializer.Serialize(changes, Json);
            if (audit.Actor == "Anonymous" && OwnerOf(entry.Entity) is { } owner)
            {
                // Registration and emailed account links are used by the account's owner.
                audit.Actor = owner.Email;
            }

            pending.Add(new Pending(entry, audit));
        }

        return pending;
    }

    /// <summary>Fills in identifiers the database generated.</summary>
    public static void Complete(IEnumerable<Pending> pending)
    {
        foreach (var (entry, audit) in pending)
        {
            if (audit.Action != AuditEntry.Created)
            {
                continue;
            }

            audit.EntityId = KeyOf(entry);
            audit.Target = Shorten(Rules[entry.Metadata.ClrType].Target(entry.Entity), 256);
        }
    }

    public static AuditEntry Create(HttpContext? context, string action, string type, string id, string target)
    {
        var user = context?.User;
        int? userId = int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : null;
        var deviceId = user?.FindFirstValue(DeviceAuthenticationHandler.DeviceIdClaim);
        return new AuditEntry
        {
            ActorUserId = userId,
            Actor = user?.FindFirstValue(ClaimTypes.Email) ?? (deviceId is null ? "Anonymous" : $"Device {deviceId}"),
            Action = action,
            EntityType = type,
            EntityId = id,
            Target = Shorten(target, 256),
            IpAddress = context?.Connection.RemoteIpAddress?.ToString()
        };
    }

    private static User? OwnerOf(object entity) => entity switch
    {
        User user => user,
        Developer developer => developer.User,
        Device device => device.Developer?.User,
        _ => null
    };

    private static List<AuditChange> ReadChanges(EntityEntry entry, Rule rule)
    {
        var changes = new List<AuditChange>();
        if (entry.State != EntityState.Modified)
        {
            return changes;
        }

        foreach (var field in rule.Fields)
        {
            var property = entry.Property(field);
            if (!property.IsModified || Equals(property.OriginalValue, property.CurrentValue))
            {
                continue;
            }

            changes.Add(rule.Secrets?.Contains(field) == true
                ? new AuditChange(field is nameof(User.PasswordHash) ? "Password" : "Value", Hidden, Hidden)
                : new AuditChange(field, Format(property.OriginalValue), Format(property.CurrentValue)));
        }

        return changes;
    }

    private static string KeyOf(EntityEntry entry) =>
        string.Join('-', entry.Metadata.FindPrimaryKey()!.Properties.Select(property => entry.Property(property.Name).CurrentValue));

    private static string? Format(object? value) => value switch
    {
        null => null,
        DateTime time => time.ToString("u", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => Shorten(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, MaxValueLength)
    };

    private static string Shorten(string value, int length) => value.Length <= length ? value : value[..(length - 1)] + "…";
}
