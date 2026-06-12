namespace DVault.Webhooks.Shared.Keys;

/// <summary>
/// In-memory key provider for the unit tier and the slice-1 scaffold. The
/// OpenBao/VaultSharp provider arrives in slice 2.
/// </summary>
public sealed class InMemoryPartnerKeyProvider : IPartnerKeyProvider
{
    private readonly Dictionary<string, List<PartnerPublicKey>> _keys = new();

    public void SetKeys(string partnerId, params PartnerPublicKey[] keys)
        => _keys[partnerId] = keys.OrderByDescending(k => k.Version).ToList();

    public Task<IReadOnlyList<PartnerPublicKey>> GetActiveKeysAsync(string partnerId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<PartnerPublicKey>>(
            _keys.TryGetValue(partnerId, out var keys) ? keys : Array.Empty<PartnerPublicKey>());

    public Task<bool> IsRegisteredPartnerAsync(string partnerId, CancellationToken cancellationToken = default)
        => Task.FromResult(_keys.ContainsKey(partnerId));
}
