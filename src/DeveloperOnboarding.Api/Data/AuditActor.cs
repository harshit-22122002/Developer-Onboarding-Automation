using System.Security.Claims;
using DeveloperOnboarding.Api.Security;

namespace DeveloperOnboarding.Api.Data;

/// <summary>Who is making the change that the audit log records.</summary>
public interface IAuditActor
{
    int? UserId { get; }
    string Name { get; }
    string? IpAddress { get; }
    bool IsAnonymous { get; }
}

/// <summary>Reads the signed-in user or paired device from the current HTTP request.</summary>
public class HttpAuditActor : IAuditActor
{
    private readonly IHttpContextAccessor _http;

    public HttpAuditActor(IHttpContextAccessor http)
    {
        _http = http;
    }

    public int? UserId => int.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed) ? parsed : null;

    public string Name =>
        User?.FindFirstValue(ClaimTypes.Email)
        ?? (DeviceId is null ? (HasRequest ? "Anonymous" : "System") : $"Device {DeviceId}");

    public string? IpAddress => _http.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public bool IsAnonymous => HasRequest && User?.FindFirstValue(ClaimTypes.Email) is null && DeviceId is null;

    private ClaimsPrincipal? User => _http.HttpContext?.User;
    private string? DeviceId => User?.FindFirstValue(DeviceAuthenticationHandler.DeviceIdClaim);
    private bool HasRequest => _http.HttpContext is not null;
}

/// <summary>Used when a save runs outside a request and no actor was registered.</summary>
public sealed class SystemAuditActor : IAuditActor
{
    public int? UserId => null;
    public string Name => "System";
    public string? IpAddress => null;
    public bool IsAnonymous => false;
}
