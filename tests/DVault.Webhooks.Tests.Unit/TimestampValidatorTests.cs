using DVault.Webhooks.Shared.Signing;
using Microsoft.Extensions.Time.Testing;

namespace DVault.Webhooks.Tests.Unit;

/// <summary>The ±300 s window rejects in both directions — future timestamps
/// are as invalid as stale ones (spec §4.6 clock-skew/replay guard).</summary>
public class TimestampValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly WebhookTimestampValidator _validator =
        new(new FakeTimeProvider(Now));

    private static string UnixSecondsAt(int offsetSeconds)
        => Now.AddSeconds(offsetSeconds).ToUnixTimeSeconds().ToString();

    [Theory]
    [InlineData(0)]
    [InlineData(-300)] // inclusive boundary, past
    [InlineData(300)]  // inclusive boundary, future
    [InlineData(-42)]
    [InlineData(42)]
    public void Timestamps_within_tolerance_accept(int offsetSeconds)
    {
        Assert.True(_validator.IsWithinTolerance(UnixSecondsAt(offsetSeconds)));
    }

    [Theory]
    [InlineData(-301)]   // stale
    [InlineData(301)]    // future — rejected in both directions
    [InlineData(-86400)]
    [InlineData(86400)]
    public void Timestamps_outside_tolerance_reject(int offsetSeconds)
    {
        Assert.False(_validator.IsWithinTolerance(UnixSecondsAt(offsetSeconds)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("-1")]                    // sign disallowed by strict parse
    [InlineData("+1750000000")]
    [InlineData(" 1750000000")]
    [InlineData("1750000000.5")]
    [InlineData("99999999999999999999")]  // overflows long
    [InlineData("999999999999")]          // beyond DateTimeOffset range guard
    public void Unparseable_timestamps_reject_without_throwing(string timestamp)
    {
        Assert.False(_validator.IsWithinTolerance(timestamp));
    }
}
