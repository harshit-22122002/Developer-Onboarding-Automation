using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

/// <summary>Developers see and decide their own tasks; admins can monitor all of them.</summary>
[ApiController]
[Route("api")]
public class TasksController : ControllerBase
{
    private readonly TaskService _tasks;

    public TasksController(TaskService tasks)
    {
        _tasks = tasks;
    }

    [HttpGet("plans")]
    public async Task<ActionResult<List<PlanDto>>> GetPlans([FromQuery] bool includeSuperseded = false) =>
        Ok(await _tasks.GetPlansAsync(includeSuperseded));

    [HttpGet("tasks")]
    public async Task<ActionResult<List<TaskDto>>> GetTasks([FromQuery] string? status) => Ok(await _tasks.GetTasksAsync(status));

    [HttpGet("tasks/pending-approval")]
    public async Task<ActionResult<List<TaskDto>>> GetPending() => Ok(await _tasks.GetTasksAsync("AwaitingApproval"));

    [HttpGet("tasks/{id:int}")]
    public async Task<ActionResult<TaskDetailDto>> GetById(int id) => Ok(await _tasks.GetDetailAsync(id));

    [HttpGet("tasks/{id:int}/logs")]
    public async Task<ActionResult<List<ExecutionLogDto>>> GetLogs(int id) => Ok(await _tasks.GetLogsAsync(id));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/{id:int}/approve")]
    public async Task<ActionResult<TaskDto>> Approve(int id, DecisionRequest? request) =>
        Ok(await _tasks.DecideAsync(id, TaskApproval.Approve, request?.Comment));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/{id:int}/reject")]
    public async Task<ActionResult<TaskDto>> Reject(int id, DecisionRequest? request) =>
        Ok(await _tasks.DecideAsync(id, TaskApproval.Reject, request?.Comment));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/bulk")]
    public async Task<ActionResult<BulkDecisionResult>> Bulk(BulkDecisionRequest request) => Ok(await _tasks.DecideManyAsync(request));

    [Authorize(Roles = RoleNames.Developer)]
    [HttpPost("tasks/{id:int}/retry")]
    public async Task<ActionResult<TaskDto>> Retry(int id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] RetryRequest? request = null) =>
        Ok(await _tasks.RetryAsync(id, request?.OverwriteLocalValues ?? false));
}
