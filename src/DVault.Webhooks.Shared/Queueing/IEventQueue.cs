namespace DVault.Webhooks.Shared.Queueing;

public enum EnqueueOutcome
{
    /// <summary>First sighting — dedupe key claimed and event enqueued.</summary>
    Accepted,

    /// <summary>Dedupe key already claimed within the 24 h window.</summary>
    Duplicate,
}

public sealed record EnqueueResult(EnqueueOutcome Outcome, string? EventId);

/// <summary>
/// Ingestion-side queue boundary. The dedupe claim (<c>SET NX EX</c>, 24 h, keyed
/// <c>{partner_id}:{webhook-id}</c>) and the stream append execute as one atomic
/// Redis script — no window in which an event is marked seen but never enqueued
/// (ADR-0012/0014). The Redis Streams implementation arrives in slice 3.
/// </summary>
public interface IEventQueue
{
    Task<EnqueueResult> EnqueueIfNewAsync(QueuedEvent @event, CancellationToken cancellationToken = default);
}

/// <summary>Slice-1 stub: accepts everything without dedupe or persistence.</summary>
public sealed class NoOpEventQueue : IEventQueue
{
    public Task<EnqueueResult> EnqueueIfNewAsync(QueuedEvent @event, CancellationToken cancellationToken = default)
        => Task.FromResult(new EnqueueResult(EnqueueOutcome.Accepted, @event.WebhookId));
}
