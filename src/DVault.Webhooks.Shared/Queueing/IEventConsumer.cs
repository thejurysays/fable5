namespace DVault.Webhooks.Shared.Queueing;

/// <summary>
/// Worker-side stream boundary: consumer-group reads with pending-message reclaim
/// for crashed consumers (spec §4.3, ADR-0012). The Redis Streams implementation
/// arrives in slice 5.
/// </summary>
public interface IEventConsumer
{
    /// <summary>Runs the consume loop, invoking <paramref name="handler"/> once per
    /// delivered message, until cancellation. At-least-once delivery — handlers
    /// must be idempotent.</summary>
    Task ConsumeAsync(Func<QueuedEvent, CancellationToken, Task> handler, CancellationToken cancellationToken);
}

/// <summary>Slice-1 stub: delivers nothing and waits for cancellation.</summary>
public sealed class NoOpEventConsumer : IEventConsumer
{
    public Task ConsumeAsync(Func<QueuedEvent, CancellationToken, Task> handler, CancellationToken cancellationToken)
        => CancellationTasks.WaitUntilCancelledAsync(cancellationToken);
}
