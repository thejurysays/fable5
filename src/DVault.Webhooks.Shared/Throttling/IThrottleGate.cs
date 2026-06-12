namespace DVault.Webhooks.Shared.Throttling;

/// <summary>
/// Outcome of a throttle check. When not allowed, <see cref="RetryAfter"/> feeds
/// the 429 <c>Retry-After</c> header. When allowed, <see cref="InFlightSlot"/>
/// must be disposed when the request completes; the underlying slot is a
/// per-request Redis key with a 30 s TTL so crashed requests free themselves
/// (spec §4.5, ADR-0014).
/// </summary>
public sealed record ThrottleResult(bool Allowed, TimeSpan? RetryAfter, IAsyncDisposable? InFlightSlot)
{
    public static ThrottleResult Rejected(TimeSpan retryAfter) => new(false, retryAfter, null);
}

/// <summary>
/// Throttle boundary covering the coarse global pre-throttle, the per-partner
/// token bucket, and the per-partner in-flight cap — all atomic Redis operations
/// keyed on the route partner id, entered only after the registered-partner check
/// so unregistered ids create no state (ADR-0014). Implementation arrives in
/// slice 4.
/// </summary>
public interface IThrottleGate
{
    Task<ThrottleResult> TryEnterAsync(string partnerId, CancellationToken cancellationToken = default);
}

/// <summary>Slice-1 stub: always admits.</summary>
public sealed class AllowAllThrottleGate : IThrottleGate
{
    private sealed class NoOpSlot : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public Task<ThrottleResult> TryEnterAsync(string partnerId, CancellationToken cancellationToken = default)
        => Task.FromResult(new ThrottleResult(true, null, new NoOpSlot()));
}
