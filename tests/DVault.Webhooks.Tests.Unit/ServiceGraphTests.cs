using DVault.Webhooks.Shared.Audit;
using DVault.Webhooks.Shared.Keys;
using DVault.Webhooks.Shared.Queueing;
using DVault.Webhooks.Shared.Signing;
using DVault.Webhooks.Shared.Store;
using DVault.Webhooks.Shared.Throttling;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DVault.Webhooks.Tests.Unit;

public class ServiceGraphTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ServiceGraphTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(typeof(TimeProvider))]
    [InlineData(typeof(IPartnerKeyProvider))]
    [InlineData(typeof(ISignatureVerifier))]
    [InlineData(typeof(WebhookTimestampValidator))]
    [InlineData(typeof(IAuditSink))]
    [InlineData(typeof(IEventQueue))]
    [InlineData(typeof(IEventConsumer))]
    [InlineData(typeof(IDeadLetterSink))]
    [InlineData(typeof(IThrottleGate))]
    [InlineData(typeof(IAccessStore))]
    public void Receiver_service_graph_resolves_every_boundary(Type boundary)
    {
        var resolved = _factory.Services.GetRequiredService(boundary);

        Assert.NotNull(resolved);
    }
}
