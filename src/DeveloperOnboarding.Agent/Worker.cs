namespace DeveloperOnboarding.Agent;

public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IHttpClientFactory _httpClientFactory;

    public Worker(ILogger<Worker> logger, IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var client = _httpClientFactory.CreateClient("Api");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var response = await client.GetAsync("/api/health", stoppingToken);
                _logger.LogInformation("Local Agent heartbeat check returned {StatusCode} at {Time}", response.StatusCode, DateTimeOffset.Now);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Local Agent could not reach the API. Retrying.");
            }

            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }
}
