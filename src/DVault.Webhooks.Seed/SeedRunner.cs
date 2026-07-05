using System.Text.Json;
using DVault.Webhooks.Shared.Keys;
using DVault.Webhooks.Shared.Signing;
using DVault.Webhooks.Shared.Store;
using VaultSharp;
using VaultSharp.V1.AuthMethods.Token;
using VaultSharp.V1.SystemBackend;

namespace DVault.Webhooks.Seed;

public sealed class SeedOptions
{
    public required string Address { get; init; }
    public required string RootToken { get; init; }
    public required string OutputDirectory { get; init; }
    public string PartnerId { get; init; } = "acme-corp";
}

/// <summary>What the seed produced. Tokens and the private key stay in memory
/// for the integration tier only — the compose host writes them to the seed
/// output volume and discards them.</summary>
public sealed record SeedResult(string PartnerId, Ed25519KeyPair KeyPair, string ReceiverToken, string SenderToken, string OutputDirectory);

/// <summary>
/// Simulates the partner registration ceremony (spec §4.3 Seeding, ADR-0010):
/// generates the partner's Ed25519 keypair, writes the public key as a KV v2
/// version at <c>{mount}/partners/{partner_id}</c> and the private key to the
/// sender-only path, creates the scoped policies and per-service tokens
/// (receiver read-only on public keys; sender confined to its path — ADR-0014),
/// and writes the access-store fixture file. The dev root token is consumed
/// here alone and never reaches the receiver or sender containers.
/// </summary>
public sealed class SeedRunner
{
    public const string ReceiverPolicyName = "webhook-receiver";
    public const string SenderPolicyName = "webhook-sender";
    public const string ReceiverTokenFileName = "receiver.token";
    public const string SenderTokenFileName = "sender.token";
    public const string FixtureFileName = "fixtures.json";

    /// <summary>Sender-only KV path prefix — never readable by the receiver.</summary>
    public const string SenderPath = "sender";

    /// <summary>Per-service output subdirectories. All containers run as the
    /// same non-root uid, so file modes cannot compartmentalize — each service
    /// mounts only its own subdirectory's volume (slice 3 receiver, slice 8
    /// sender) and the sender token never becomes readable from the receiver
    /// (ADR-0014).</summary>
    public const string ReceiverOutputSubdirectory = "receiver";
    public const string SenderOutputSubdirectory = "sender";

    /// <summary>Field name holding the PEM private key at the sender path.</summary>
    public const string PrivateKeyField = "private_key";

    private readonly SeedOptions _options;

    public SeedRunner(SeedOptions options)
    {
        _options = options;
    }

    public async Task<SeedResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var root = OpenBaoClient.Create(_options.Address, _options.RootToken);

        // 1. The registration ceremony: in production the partner generates this
        //    pair and shares only the public key; the seed plays both parties.
        var keyPair = Ed25519KeyPair.Generate();

        await root.V1.Secrets.KeyValue.V2.WriteSecretAsync(
            $"{OpenBaoOptions.DefaultPartnersPath}/{_options.PartnerId}",
            new Dictionary<string, object> { [OpenBaoPartnerKeyProvider.PublicKeyField] = Ed25519KeyPair.EncodePublicKeyPem(keyPair.PublicKey) },
            mountPoint: OpenBaoOptions.DefaultMount);

        await root.V1.Secrets.KeyValue.V2.WriteSecretAsync(
            $"{SenderPath}/{_options.PartnerId}",
            new Dictionary<string, object> { [PrivateKeyField] = Ed25519KeyPair.EncodePrivateKeyPem(keyPair.PrivateKey) },
            mountPoint: OpenBaoOptions.DefaultMount);

        // 2. Scoped policies: the receiver can read/enumerate public keys and
        //    nothing else — it holds no forgery-capable material (ADR-0014).
        await root.V1.System.WriteACLPolicyAsync(new ACLPolicy
        {
            Name = ReceiverPolicyName,
            Policy = $$"""
                path "{{OpenBaoOptions.DefaultMount}}/data/{{OpenBaoOptions.DefaultPartnersPath}}/*" { capabilities = ["read"] }
                path "{{OpenBaoOptions.DefaultMount}}/metadata/{{OpenBaoOptions.DefaultPartnersPath}}/*" { capabilities = ["read"] }
                path "{{OpenBaoOptions.DefaultMount}}/metadata/{{OpenBaoOptions.DefaultPartnersPath}}" { capabilities = ["list"] }
                """,
        });
        await root.V1.System.WriteACLPolicyAsync(new ACLPolicy
        {
            Name = SenderPolicyName,
            Policy = $$"""
                path "{{OpenBaoOptions.DefaultMount}}/data/{{SenderPath}}/*" { capabilities = ["read"] }
                """,
        });

        var receiverToken = await CreateTokenAsync(root, ReceiverPolicyName);
        var senderToken = await CreateTokenAsync(root, SenderPolicyName);

        // 3. Seed outputs, compartmentalized per consumer: the receiver's
        //    subdirectory gets its token plus the access-store fixture it loads
        //    at startup (slice 5); the sender's gets only its token.
        var receiverDirectory = Directory.CreateDirectory(Path.Combine(_options.OutputDirectory, ReceiverOutputSubdirectory)).FullName;
        var senderDirectory = Directory.CreateDirectory(Path.Combine(_options.OutputDirectory, SenderOutputSubdirectory)).FullName;
        await WriteSecretFileAsync(Path.Combine(receiverDirectory, ReceiverTokenFileName), receiverToken, cancellationToken);
        await WriteSecretFileAsync(Path.Combine(senderDirectory, SenderTokenFileName), senderToken, cancellationToken);
        await File.WriteAllTextAsync(
            Path.Combine(receiverDirectory, FixtureFileName),
            JsonSerializer.Serialize(FixtureSnapshot(), new JsonSerializerOptions { WriteIndented = true }),
            cancellationToken);

        return new SeedResult(_options.PartnerId, keyPair, receiverToken, senderToken, _options.OutputDirectory);
    }

    private static async Task<string> CreateTokenAsync(IVaultClient root, string policyName)
    {
        var response = await root.V1.Auth.Token.CreateTokenAsync(new CreateTokenRequest
        {
            Policies = [policyName],
            NoParent = true, // Orphaned: not revoked with the seed's root session.
            NoDefaultPolicy = true,
            Renewable = false,
            DisplayName = policyName,
        });
        return response.AuthInfo.ClientToken;
    }

    private static async Task WriteSecretFileAsync(string path, string content, CancellationToken cancellationToken)
    {
        await File.WriteAllTextAsync(path, content, cancellationToken);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    /// <summary>Demo population for the in-memory access store (spec §4.2: the
    /// domain store is deliberately non-durable and reseeded every start).</summary>
    private static AccessStoreSnapshot FixtureSnapshot() => new(
        Users:
        [
            new UserRecord("u-alice", "active"),
            new UserRecord("u-bob", "active"),
            new UserRecord("u-carol", "active"),
        ],
        Devices:
        [
            new DeviceRecord("d-alice-laptop", "u-alice", "trusted"),
            new DeviceRecord("d-bob-phone", "u-bob", "trusted"),
        ],
        Sessions:
        [
            new SessionRecord("s-alice-1", "u-alice", "d-alice-laptop", Active: true),
            new SessionRecord("s-alice-2", "u-alice", DeviceId: null, Active: true),
            new SessionRecord("s-bob-1", "u-bob", "d-bob-phone", Active: true),
        ],
        Violations: []);
}
