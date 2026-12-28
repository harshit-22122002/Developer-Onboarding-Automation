using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Api.Services;

public class MonitoringWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly MonitoringOptions _options;
    private readonly ILogger<MonitoringWorker> _logger;

    public MonitoringWorker(IServiceScopeFactory scopes, IOptions<MonitoringOptions> options, ILogger<MonitoringWorker> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _options.CheckEveryMinutes)));
        try
        {
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<MonitoringService>().RunAsync(DateTime.UtcNow);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(exception, "Scheduled monitoring failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The API is shutting down.
        }
    }
}
