namespace DVault.Webhooks.Shared.Queueing;

/// <summary>
/// The message shape carried on the events stream from ingestion to the worker.
/// The correlation id propagates through queue, worker, logs, and audit entries
/// (spec §4.3).
/// </summary>
public sealed record QueuedEvent
{
    public required string WebhookId { get; init; }
    public required string PartnerId { get; init; }
    public required string EventType { get; init; }
    public required string CorrelationId { get; init; }
    public required string EnvelopeJson { get; init; }
}
