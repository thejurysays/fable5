namespace DVault.Webhooks.Shared.Queueing;

public sealed record DeadLetterAttempt(int Attempt, DateTimeOffset At, string Error);

/// <summary>
/// Dead-letter boundary: poison messages land here with the failure reason and
/// attempt history after retries are exhausted (or immediately, when
/// non-retryable) — spec §4.3. The DLQ stream implementation arrives in slice 5.
/// </summary>
public interface IDeadLetterSink
{
    Task WriteAsync(QueuedEvent @event, string reason, IReadOnlyList<DeadLetterAttempt> attempts, CancellationToken cancellationToken = default);
}

/// <summary>Slice-1 stub.</summary>
public sealed class NoOpDeadLetterSink : IDeadLetterSink
{
    public Task WriteAsync(QueuedEvent @event, string reason, IReadOnlyList<DeadLetterAttempt> attempts, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
