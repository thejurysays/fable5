namespace DVault.Webhooks.Shared.Keys;

/// <summary>
/// One active public-key version for a partner. A partner holds at most two
/// active versions during a rotation overlap (spec §4.5).
/// </summary>
public sealed record PartnerPublicKey(int Version, byte[] PublicKey);

/// <summary>
/// Boundary to the partner key store (OpenBao KV v2 in production, in-memory in
/// tests — ADR-0010/0011). Implementations cache with a TTL ≤ 60 s so revocation
/// propagates without restart; unknown partners are negative-cached for 60 s.
/// </summary>
public interface IPartnerKeyProvider
{
    /// <summary>Active public-key versions for the partner, newest first.
    /// Empty when the partner is unknown or has no active keys.</summary>
    Task<IReadOnlyList<PartnerPublicKey>> GetActiveKeysAsync(string partnerId, CancellationToken cancellationToken = default);

    /// <summary>Cached registered-partner check — consulted before any Redis or
    /// OpenBao state is created for a claimed id (ADR-0014).</summary>
    Task<bool> IsRegisteredPartnerAsync(string partnerId, CancellationToken cancellationToken = default);
}
