namespace DVault.Webhooks.Shared;

public static class CancellationTasks
{
    /// <summary>Idles until the token fires, completing normally on cancellation —
    /// the shutdown idiom for slice stubs that have nothing to do yet.</summary>
    public static async Task WaitUntilCancelledAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }
}
