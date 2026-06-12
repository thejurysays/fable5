namespace DVault.Webhooks.Shared.Store;

/// <summary>
/// Slice-1 stub: empty store. Fixture seeding arrives in slice 2, mutations in
/// slice 5.
/// </summary>
public sealed class InMemoryAccessStore : IAccessStore
{
    public AccessStoreSnapshot Snapshot()
        => new(Array.Empty<UserRecord>(), Array.Empty<DeviceRecord>(), Array.Empty<SessionRecord>(), Array.Empty<ViolationRecord>());
}
