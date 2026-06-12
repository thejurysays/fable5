using StackExchange.Redis;

namespace DVault.Webhooks.Tests.Integration;

public class RedisSmokeTests : IClassFixture<RedisContainerFixture>
{
    private readonly RedisContainerFixture _redis;

    public RedisSmokeTests(RedisContainerFixture redis)
    {
        _redis = redis;
    }

    [Fact]
    public async Task Authenticated_ping_succeeds_against_fixture_redis()
    {
        await using var connection = await ConnectionMultiplexer.ConnectAsync(_redis.ConnectionString);

        var latency = await connection.GetDatabase().PingAsync();

        Assert.True(latency >= TimeSpan.Zero);
    }
}
