using DeveloperOnboarding.Api.Common;
using DeveloperOnboarding.Api.Entities;
using DeveloperOnboarding.Api.Repositories;
using DeveloperOnboarding.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

/// <summary>Continues installations that were waiting for Windows to restart.</summary>
public class RestartResumeService
{
    private readonly IRepository<OnboardingTask> _tasks;
    private readonly OnboardingProgressService _progress;
    private readonly OnboardingPolicy _policy;
    private readonly ILogger<RestartResumeService> _logger;

    public RestartResumeService(IRepository<OnboardingTask> tasks, OnboardingProgressService progress, IOptions<OnboardingPolicy> policy,
        ILogger<RestartResumeService> logger)
    {
        _tasks = tasks;
        _progress = progress;
        _policy = policy.Value;
        _logger = logger;
    }

    public static IQueryable<OnboardingTask> Waiting(IQueryable<OnboardingTask> tasks, int deviceId) =>
        tasks.Where(task => task.Plan.Scan.DeviceId == deviceId && task.RestartPendingSince != null && task.Status == TaskStates.Failed
            && task.Plan.Status == SetupPlan.Active && !task.Plan.Project.IsArchived
            && task.Plan.Developer.DeveloperProjects.Any(link => link.ProjectId == task.Plan.ProjectId));

    public async Task<ResumeResponse> ResumeAsync(int deviceId, ResumeRequest request)
    {
        if (request.BootedAt == default)
        {
            throw AppException.Invalid("bootedAt", "The time Windows started is missing.");
        }

        var bootedAt = request.BootedAt.ToUniversalTime();
        var waiting = await Waiting(_tasks.Query(), deviceId).Include(task => task.Plan).Include(task => task.Approvals).ToListAsync();
        var ready = waiting.Where(task => task.RestartPendingSince < bootedAt).ToList();
        foreach (var task in ready)
        {
            var approval = TaskApprovals.HasValidApproval(task) ? TaskApprovals.FindLatest(task) : null;
            if (approval is not null && DateTime.UtcNow - approval.DecidedAt <= _policy.ApprovalLifetime)
            {
                task.ResumeAfterRestart();
            }
            else
            {
                task.ReviewAfterRestart();
            }
        }

        if (ready.Count > 0)
        {
            await _tasks.SaveAsync();
            await _progress.RefreshAsync(ready[0].Plan.DeveloperId);
            _logger.LogInformation("Resumed {Count} task(s) on device {DeviceId} after a restart", ready.Count, deviceId);
        }

        return new ResumeResponse(ready.Count, waiting.Count > ready.Count);
    }
}
