using System.Net;

namespace DVault.Webhooks.Tests.E2E;

[Trait("Category", "E2E")]
public class HealthzSmokeTests : IClassFixture<ComposeStackFixture>
{
    private readonly ComposeStackFixture _stack;

    public HealthzSmokeTests(ComposeStackFixture stack)
    {
        _stack = stack;
    }

    [Fact]
    public async Task Compose_stack_receiver_reports_healthy()
    {
        using var client = new HttpClient { BaseAddress = _stack.ReceiverBaseAddress };

        var response = await client.GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
