using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using DVault.Webhooks.Shared.Signing;
using VaultSharp;
using VaultSharp.Core;

namespace DVault.Webhooks.Shared.Keys;

/// <summary>
/// OpenBao (KV v2) key provider behind VaultSharp (ADR-0010). Partner public
/// keys live as versioned PEM at <c>{mount}/{partners}/{partner_id}</c>; a
/// version carrying a KV v2 <c>deletion_time</c> or destroyed flag is inactive,
/// so soft deletion revokes (spec §4.5). Results cache for ≤ 60 s on the
/// injected <see cref="TimeProvider"/> clock; unknown partners are
/// negative-cached (spec §4.3). Fail closed: an OpenBao error with an expired
/// cache propagates to the caller — verification is never skipped (spec §4.4).
/// </summary>
public sealed partial class OpenBaoPartnerKeyProvider : IPartnerKeyProvider
{
    /// <summary>Spec §4.5: at most two active versions (rotation overlap).</summary>
    public const int MaxActiveVersions = 2;

    /// <summary>Field name holding the PEM public key in each KV v2 version.</summary>
    public const string PublicKeyField = "public_key";

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex PartnerIdGrammar();

    private readonly IVaultClient _client;
    private readonly OpenBaoOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _cacheTtl;
    private readonly TimeSpan _negativeTtl;
    private readonly ConcurrentDictionary<string, CachedKeys> _keyCache = new();
    private volatile CachedPartnerSet? _partnerSet;

    public OpenBaoPartnerKeyProvider(OpenBaoOptions options, TimeProvider timeProvider)
    {
        _client = OpenBaoClient.Create(options);
        _options = options;
        _timeProvider = timeProvider;
        _cacheTtl = TimeSpan.FromSeconds(options.KeyCacheTtlSeconds);
        _negativeTtl = TimeSpan.FromSeconds(options.NegativeCacheTtlSeconds);
    }

    public async Task<IReadOnlyList<PartnerPublicKey>> GetActiveKeysAsync(string partnerId, CancellationToken cancellationToken = default)
    {
        // Defense in depth: the endpoint rejects grammar violations before any
        // OpenBao traffic (ADR-0014), but never build a store path from an
        // unvalidated id regardless of caller.
        if (!PartnerIdGrammar().IsMatch(partnerId))
        {
            return [];
        }

        var now = _timeProvider.GetUtcNow();
        if (_keyCache.TryGetValue(partnerId, out var cached) && now < cached.ExpiresAt)
        {
            return cached.Keys;
        }

        IReadOnlyList<PartnerPublicKey> keys;
        TimeSpan ttl;
        try
        {
            keys = await FetchActiveKeysAsync(partnerId);
            ttl = _cacheTtl;
        }
        catch (VaultApiException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
        {
            keys = [];
            ttl = _negativeTtl;
        }

        _keyCache[partnerId] = new CachedKeys(now + ttl, keys);
        return keys;
    }

    public async Task<bool> IsRegisteredPartnerAsync(string partnerId, CancellationToken cancellationToken = default)
    {
        if (!PartnerIdGrammar().IsMatch(partnerId))
        {
            return false;
        }

        // One cached set answers every id — an unknown id costs no OpenBao
        // round trip within the refresh cycle (spec §4.3 negative caching).
        var now = _timeProvider.GetUtcNow();
        var set = _partnerSet;
        if (set is null || now >= set.ExpiresAt)
        {
            set = new CachedPartnerSet(now + _cacheTtl, await FetchPartnerSetAsync());
            _partnerSet = set;
        }

        return set.PartnerIds.Contains(partnerId);
    }

    private async Task<IReadOnlyList<PartnerPublicKey>> FetchActiveKeysAsync(string partnerId)
    {
        var path = $"{_options.PartnersPath}/{partnerId}";
        var metadata = await _client.V1.Secrets.KeyValue.V2.ReadSecretMetadataAsync(path, mountPoint: _options.Mount);

        var activeVersions = metadata.Data.Versions
            .Where(v => !IsInactive(v.Value))
            .Select(v => int.Parse(v.Key))
            .OrderByDescending(v => v)
            .Take(MaxActiveVersions)
            .ToList();

        var keys = new List<PartnerPublicKey>(activeVersions.Count);
        foreach (var version in activeVersions)
        {
            var secret = await _client.V1.Secrets.KeyValue.V2.ReadSecretAsync(path, version, mountPoint: _options.Mount);
            if (secret.Data.Data.TryGetValue(PublicKeyField, out var pem) && pem?.ToString() is { Length: > 0 } pemText)
            {
                keys.Add(new PartnerPublicKey(version, Ed25519KeyPair.DecodePublicKeyPem(pemText)));
            }
        }

        return keys;
    }

    private async Task<HashSet<string>> FetchPartnerSetAsync()
    {
        try
        {
            var paths = await _client.V1.Secrets.KeyValue.V2.ReadSecretPathsAsync(_options.PartnersPath, mountPoint: _options.Mount);
            return paths.Data.Keys.ToHashSet(StringComparer.Ordinal);
        }
        catch (VaultApiException ex) when (ex.HttpStatusCode == HttpStatusCode.NotFound)
        {
            // LIST on an empty prefix is a 404: no partners registered yet.
            return [];
        }
    }

    private static bool IsInactive(VaultSharp.V1.Commons.SecretMetadata version)
        => version.Destroyed || !string.IsNullOrEmpty(version.DeletionTime);

    private sealed record CachedKeys(DateTimeOffset ExpiresAt, IReadOnlyList<PartnerPublicKey> Keys);

    private sealed record CachedPartnerSet(DateTimeOffset ExpiresAt, HashSet<string> PartnerIds);
}
