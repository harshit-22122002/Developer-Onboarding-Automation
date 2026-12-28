using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api/environment")]
public class EnvironmentController : ControllerBase
{
    private readonly EnvironmentService _environment;

    public EnvironmentController(EnvironmentService environment)
    {
        _environment = environment;
    }

    [HttpGet("{deviceId:int}")]
    public async Task<ActionResult<ScanDto>> GetLatest(int deviceId) => Ok(await _environment.GetLatestAsync(deviceId));

    [HttpGet("{deviceId:int}/history")]
    public async Task<ActionResult<List<ScanSummaryDto>>> GetHistory(int deviceId) => Ok(await _environment.GetHistoryAsync(deviceId));
}

[ApiController]
[Route("api/ai")]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(RateLimits.Analysis)]
public class AIController : ControllerBase
{
    private readonly PlanService _plans;
    private readonly TaskService _tasks;

    public AIController(PlanService plans, TaskService tasks)
    {
        _plans = plans;
        _tasks = tasks;
    }

    [HttpPost("analyze-environment")]
    public async Task<ActionResult<EnvironmentAnalysis>> AnalyzeEnvironment(AnalyzeEnvironmentRequest request) =>
        Ok(await _plans.AnalyzeAsync(request.DeviceId, request.ProjectId));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("generate-plan")]
    public async Task<ActionResult<PlanDto>> GeneratePlan(GeneratePlanRequest request) =>
        Ok(await _plans.GenerateAsync(request.DeviceId, request.ProjectId));

    [HttpPost("analyze-error")]
    public async Task<ActionResult<ErrorAnalysisDto>> AnalyzeError(AnalyzeErrorRequest request) =>
        Ok(await _tasks.AnalyzeErrorAsync(request.TaskId));
}
