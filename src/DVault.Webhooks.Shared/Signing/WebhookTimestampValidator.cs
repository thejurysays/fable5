using System.Globalization;

namespace DVault.Webhooks.Shared.Signing;

/// <summary>
/// The ±300 s <c>webhook-timestamp</c> replay/skew window, enforced in both
/// directions (spec §4.3/§4.6). Time comes from the injected
/// <see cref="TimeProvider"/> so the unit tier can pin the clock (ADR-0009).
/// </summary>
public sealed class WebhookTimestampValidator
{
    /// <summary>Spec-fixed tolerance; inclusive at the boundary.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(300);

    // DateTimeOffset.FromUnixTimeSeconds throws above this (year 9999).
    private const long MaxUnixSeconds = 253402300799;

    private readonly TimeProvider _timeProvider;

    public WebhookTimestampValidator(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    /// <summary>True iff the header parses as strict non-negative unix seconds
    /// and lies within the tolerance window. Fail closed on anything else.</summary>
    public bool IsWithinTolerance(string webhookTimestamp)
    {
        // NumberStyles.None: no sign, no whitespace, no separators.
        if (!long.TryParse(webhookTimestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var unixSeconds)
            || unixSeconds > MaxUnixSeconds)
        {
            return false;
        }

        var skew = _timeProvider.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        return skew >= -Tolerance && skew <= Tolerance;
    }
}
