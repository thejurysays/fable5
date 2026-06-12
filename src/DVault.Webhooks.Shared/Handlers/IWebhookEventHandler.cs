using DVault.Webhooks.Shared.Queueing;

namespace DVault.Webhooks.Shared.Handlers;

/// <summary>
/// One handler per supported event type; the worker routes by <c>type</c>
/// (spec §4.3). Handlers are idempotent — replaying the same event id yields the
/// same final state and no duplicate records (spec §4.5). Concrete handlers
/// arrive in slice 5.
/// </summary>
public interface IWebhookEventHandler
{
    /// <summary>The envelope <c>type</c> this handler owns, e.g. <c>user.deprovisioned</c>.</summary>
    string EventType { get; }

    Task HandleAsync(QueuedEvent @event, CancellationToken cancellationToken = default);
}
