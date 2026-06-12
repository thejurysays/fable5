namespace DVault.Webhooks.Shared.Store;

public sealed record UserRecord(string UserId, string Status);
public sealed record DeviceRecord(string DeviceId, string UserId, string Trust);
public sealed record SessionRecord(string SessionId, string UserId, string? DeviceId, bool Active);
public sealed record ViolationRecord(string EventId, string PolicyId, string UserId, string Severity);

/// <summary>Read model served by <c>GET /v1/state</c> (spec §4.3).</summary>
public sealed record AccessStoreSnapshot(
    IReadOnlyList<UserRecord> Users,
    IReadOnlyList<DeviceRecord> Devices,
    IReadOnlyList<SessionRecord> Sessions,
    IReadOnlyList<ViolationRecord> Violations);

/// <summary>
/// The in-memory domain store (deliberately non-durable — spec §4.2, ADR-0004).
/// Seeded from a fixture file at startup; handler mutation methods arrive with
/// the worker in slice 5.
/// </summary>
public interface IAccessStore
{
    AccessStoreSnapshot Snapshot();
}
