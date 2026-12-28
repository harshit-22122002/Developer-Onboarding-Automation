using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace DeveloperOnboarding.Api.Controllers;

/// <summary>Developers see and decide their own tasks; admins can monitor all of them.</summary>
[ApiController]
[Route("api")]
public class TasksController : ControllerBase
{
    private readonly TaskQueryService _queries;
    private readonly TaskApprovalService _approvals;

    public TasksController(TaskQueryService queries, TaskApprovalService approvals)
    {
        _queries = queries;
        _approvals = approvals;
    }

    [HttpGet("plans")]
    public async Task<ActionResult<List<PlanDto>>> GetPlans([FromQuery] bool includeSuperseded = false) =>
        Ok(await _queries.GetPlansAsync(includeSuperseded));

    [HttpGet("tasks")]
    public async Task<ActionResult<List<TaskDto>>> GetTasks([FromQuery] string? status) =>
        Ok(await _queries.GetTasksAsync(status));

    [HttpGet("tasks/pending-approval")]
    public Task<ActionResult<List<TaskDto>>> GetPending() => GetTasks(TaskStates.AwaitingApproval);

    [HttpGet("tasks/{id:int}")]
    public async Task<ActionResult<TaskDetailDto>> GetById(int id) => Ok(await _queries.GetDetailAsync(id));

    [HttpGet("tasks/{id:int}/logs")]
    public async Task<ActionResult<List<ExecutionLogDto>>> GetLogs(int id) => Ok(await _queries.GetLogsAsync(id));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/{id:int}/approve")]
    public async Task<ActionResult<TaskDto>> Approve(int id, DecisionRequest? request) =>
        Ok(await _approvals.DecideAsync(id, TaskApproval.Approved, request?.Comment));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/{id:int}/reject")]
    public async Task<ActionResult<TaskDto>> Reject(int id, DecisionRequest? request) =>
        Ok(await _approvals.DecideAsync(id, TaskApproval.Rejected, request?.Comment));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/bulk")]
    public async Task<ActionResult<BulkDecisionResult>> Bulk(BulkDecisionRequest request) => Ok(await _approvals.DecideManyAsync(request));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/{id:int}/retry")]
    public async Task<ActionResult<TaskDto>> Retry(int id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RetryRequest? request = null) =>
        Ok(await _approvals.RetryAsync(id, request?.OverwriteLocalValues ?? false));
}
