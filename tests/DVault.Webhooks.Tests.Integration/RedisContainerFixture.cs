using DotNet.Testcontainers.Builders;
using Testcontainers.Redis;

namespace DVault.Webhooks.Tests.Integration;

/// <summary>
/// Fixture-managed Redis container for the integration tier (ADR-0008/0009).
/// Runs with a required password, matching the compose stack's authenticated
/// Redis posture (ADR-0014). Later slices share this fixture for queue, dedupe,
/// and throttle tests.
/// </summary>
public sealed class RedisContainerFixture : IAsyncLifetime
{
    public const string Password = "integration-test-password";

    /// <summary>Keep in step with the redis image in docker-compose.yml — the
    /// integration tier exists to validate against the demo stack's Redis.</summary>
    public const string Image = "redis:7.4-alpine";

    private readonly RedisContainer _container = new RedisBuilder(Image)
        .WithCommand("--requirepass", Password)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilCommandIsCompleted("redis-cli", "-a", Password, "ping"))
        .Build();

    public string ConnectionString => $"{_container.GetConnectionString()},password={Password}";

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
