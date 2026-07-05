namespace DVault.Webhooks.Shared.Keys;

/// <summary>
/// Connection and cache settings for the OpenBao-backed key provider, bindable
/// from the <c>OpenBao</c> config section. The token is supplied directly (tests)
/// or via a file path (the seed writes per-service scoped tokens to the shared
/// volume — ADR-0014); it never comes from committed config.
/// </summary>
public sealed class OpenBaoOptions
{
    public const string SectionName = "OpenBao";

    /// <summary>Canonical KV v2 layout — the seed writes and the provider reads
    /// through these same constants so the paths cannot drift apart.</summary>
    public const string DefaultMount = "secret";
    public const string DefaultPartnersPath = "partners";

    public string Address { get; set; } = "http://localhost:8200";

    /// <summary>Service token value. Exactly one of this or
    /// <see cref="TokenFilePath"/> must be set.</summary>
    public string? Token { get; set; }

    /// <summary>Path to a file holding the service token (seed output volume).</summary>
    public string? TokenFilePath { get; set; }

    /// <summary>KV v2 mount point.</summary>
    public string Mount { get; set; } = DefaultMount;

    /// <summary>Path prefix under the mount holding one entry per partner.</summary>
    public string PartnersPath { get; set; } = DefaultPartnersPath;

    /// <summary>Key/partner-set cache TTL; spec §4.3 requires ≤ 60 s so revocation
    /// propagates without restart.</summary>
    public int KeyCacheTtlSeconds { get; set; } = 60;

    /// <summary>Negative-cache TTL for unknown partner ids (spec §4.3: 60 s).</summary>
    public int NegativeCacheTtlSeconds { get; set; } = 60;
}
