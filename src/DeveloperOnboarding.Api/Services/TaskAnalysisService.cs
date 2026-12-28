using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.DTOs;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Api.Services.AI;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Explains why a task failed and keeps the explanation with its log.</summary>
public class TaskAnalysisService
{
    private readonly IRepository<TaskExecutionLog> _logs;
    private readonly TaskQueryService _queries;
    private readonly AIService _ai;

    public TaskAnalysisService(IRepository<TaskExecutionLog> logs, TaskQueryService queries, AIService ai)
    {
        _logs = logs;
        _queries = queries;
        _ai = ai;
    }

    public async Task<ErrorAnalysisDto> AnalyzeErrorAsync(int taskId)
    {
        var (task, _) = await _queries.LoadAsync(taskId);
        var log = await _logs.Query()
            .Where(item => item.TaskId == taskId && item.Result == TaskStates.Failed)
            .OrderByDescending(item => item.LogId)
            .FirstOrDefaultAsync()
            ?? throw AppException.Conflict("This task has no failed execution to analyse.");

        if (log.AnalysisCause is not null && log.AnalysisSource is not null
            && (log.AnalysisSource != AIService.RulesSource || !_ai.IsConfigured))
        {
            return new ErrorAnalysisDto(taskId, log.AnalysisCause, TaskMapper.ReadAnalysisSteps(log), log.AnalysisSource);
        }

        var (advice, source) = await _ai.AnalyzeErrorAsync(task, log);
        log.AnalysisCause = advice.PossibleCause;
        log.AnalysisSteps = string.Join('\n', advice.Steps);
        log.AnalysisSource = source;
        await _logs.SaveAsync();
        return new ErrorAnalysisDto(taskId, advice.PossibleCause, advice.Steps, source);
    }
}
