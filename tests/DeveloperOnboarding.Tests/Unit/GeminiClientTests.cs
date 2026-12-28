using System.Net;
using DeveloperOnboarding.Api.Services.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Tests.Unit;

public class GeminiClientTests
{
    private const string Answer = """{"candidates":[{"content":{"parts":[{"text":"hello"}]}}]}""";

    [Fact]
    public async Task A_busy_model_is_tried_again()
    {
        var handler = new StubHandler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);

        var result = await CreateClient(handler).GenerateJsonAsync("test", "prompt");

        Assert.Equal("hello", result);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task A_rejected_key_is_not_retried()
    {
        var handler = new StubHandler(HttpStatusCode.Unauthorized);

        var result = await CreateClient(handler).GenerateJsonAsync("test", "prompt");

        Assert.Null(result);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Repeated_failures_pause_further_calls()
    {
        var handler = new StubHandler(HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized);
        var client = CreateClient(handler);

        for (var call = 0; call < 5; call++)
        {
            Assert.Null(await client.GenerateJsonAsync("test", "prompt"));
        }

        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task A_slow_model_is_abandoned_after_the_overall_timeout()
    {
        var client = new GeminiClient(new HttpClient(new SlowHandler()),
            Options.Create(new GeminiOptions { ApiKey = "test-only", TimeoutSeconds = 1 }), NullLogger<GeminiClient>.Instance);

        Assert.Null(await client.GenerateJsonAsync("test", "prompt").WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static GeminiClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler), Options.Create(new GeminiOptions { ApiKey = "test-only" }), NullLogger<GeminiClient>.Instance);

    /// <summary>Answers each call with the next status in the list. No request leaves the computer.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _statuses;

        public StubHandler(params HttpStatusCode[] statuses) => _statuses = new Queue<HttpStatusCode>(statuses);

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var status = _statuses.Dequeue();
            var body = status == HttpStatusCode.OK ? Answer : "{}";
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
