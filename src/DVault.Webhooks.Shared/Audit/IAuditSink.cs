namespace DVault.Webhooks.Shared.Audit;

/// <summary>
/// One audit entry per terminal outcome (spec §4.3 / §4.5). Entries carry ids and
/// reasons — never raw payloads; attacker-controlled strings are length-capped and
/// escaped by the sink before writing (ADR-0014).
/// </summary>
public sealed record AuditEntry
{
    public required string Decision { get; init; }
    public required string Reason { get; init; }
    public string? PartnerId { get; init; }
    public string? WebhookId { get; init; }
    public string? EventType { get; init; }
    public string? Action { get; init; }
    public string? CorrelationId { get; init; }
}

/// <summary>
/// Append-only audit boundary (ADR-0005). v1 ships a JSON-lines file sink
/// (slice 6); Retraced is a documented future second sink (ADR-0013).
/// </summary>
public interface IAuditSink
{
    Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default);
}

/// <summary>Slice-1 stub; the file sink arrives in slice 6.</summary>
public sealed class NoOpAuditSink : IAuditSink
{
    public Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
