using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Security;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DeveloperOnboarding.Api.Controllers;

/// <summary>Device management used by the dashboard (JWT).</summary>
[ApiController]
[Route("api/agent")]
public class DevicesController : ControllerBase
{
    private readonly DeviceService _devices;

    public DevicesController(DeviceService devices)
    {
        _devices = devices;
    }

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("pairing-code")]
    public async Task<ActionResult<PairingCodeResponse>> CreatePairingCode() => Ok(await _devices.CreatePairingCodeAsync());

    [HttpGet("installer")]
    public ActionResult<AgentPackageDto> Installer([FromServices] AgentPackage package) => Ok(package.Describe());

    [HttpGet("installer/download")]
    public IActionResult DownloadInstaller([FromServices] AgentPackage package) =>
        PhysicalFile(package.RequirePath(), "application/vnd.microsoft.portable-executable", AgentPackage.FileName);

    [HttpGet("devices")]
    public async Task<ActionResult<List<DeviceDto>>> GetDevices() => Ok(await _devices.GetDevicesAsync());

    [HttpPost("disconnect")]
    public async Task<IActionResult> Disconnect(DisconnectDeviceRequest request)
    {
        await _devices.RevokeAsync(request.DeviceId);
        return Ok(new { message = "Device disconnected and its credentials revoked." });
    }

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("devices/{id:int}/scan-request")]
    public async Task<IActionResult> RequestScan(int id)
    {
        await _devices.RequestScanAsync(id);
        return Ok(new { message = "Scan requested. The agent will scan on its next heartbeat." });
    }
}

/// <summary>Endpoints called by the Local Agent. All except registration require the device key.</summary>
[ApiController]
[Route("api/agent")]
[Authorize(AuthenticationSchemes = DeviceAuthenticationHandler.SchemeName, Roles = RoleNames.Agent)]
public class AgentRuntimeController : ControllerBase
{
    private readonly DeviceService _devices;
    private readonly EnvironmentService _environment;
    private readonly TaskDispatchService _dispatch;
    private readonly TaskResultService _results;

    public AgentRuntimeController(DeviceService devices, EnvironmentService environment, TaskDispatchService dispatch,
        TaskResultService results)
    {
        _devices = devices;
        _environment = environment;
        _dispatch = dispatch;
        _results = results;
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Credentials)]
    [HttpPost("register")]
    public async Task<ActionResult<RegisterDeviceResponse>> Register(RegisterDeviceRequest request) =>
        Ok(await _devices.RegisterAsync(request));

    [HttpPost("heartbeat")]
    public async Task<ActionResult<HeartbeatResponse>> Heartbeat(HeartbeatRequest request) =>
        Ok(await _devices.HeartbeatAsync(User.DeviceId(), request));

    [HttpPost("environment/scan")]
    public async Task<ActionResult<ScanUploadResponse>> UploadScan(ScanUploadRequest request) =>
        Ok(await _environment.SaveScanAsync(User.DeviceId(), request));

    [HttpPost("tasks/resume")]
    public async Task<ActionResult<ResumeResponse>> Resume(ResumeRequest request, [FromServices] RestartResumeService resume) =>
        Ok(await resume.ResumeAsync(User.DeviceId(), request));

    [HttpGet("tasks/next")]
    public async Task<IActionResult> NextTask()
    {
        var task = await _dispatch.ClaimNextAsync(User.DeviceId());
        return task is null ? NoContent() : Ok(task);
    }

    [HttpPost("tasks/{id:int}/result")]
    public async Task<IActionResult> SubmitResult(int id, TaskResultRequest request)
    {
        await _results.SubmitResultAsync(User.DeviceId(), id, request);
        return Ok(new { message = "Result recorded." });
    }
}
