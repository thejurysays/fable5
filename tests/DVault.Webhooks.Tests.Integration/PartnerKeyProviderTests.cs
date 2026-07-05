using System.Net;
using System.Text;
using DVault.Webhooks.Seed;
using DVault.Webhooks.Shared.Keys;
using DVault.Webhooks.Shared.Signing;
using Microsoft.Extensions.Time.Testing;
using VaultSharp.Core;

namespace DVault.Webhooks.Tests.Integration;

/// <summary>
/// Slice 2 definition of done (design.md): the OpenBao provider reads seeded
/// keys, cache expiry picks up added/removed versions, soft-deleted versions
/// stop verifying, and unknown partners are negative-cached. Tests isolate by
/// partner id on the shared fixture container.
/// </summary>
[Collection(OpenBaoCollection.Name)]
public class PartnerKeyProviderTests
{
    private static readonly TimeSpan PastTtl = TimeSpan.FromSeconds(61);
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"hello":"world"}""");

    private readonly OpenBaoContainerFixture _bao;

    public PartnerKeyProviderTests(OpenBaoContainerFixture bao)
    {
        _bao = bao;
    }

    private OpenBaoPartnerKeyProvider CreateProvider(string token, TimeProvider? clock = null)
        => new(new OpenBaoOptions { Address = _bao.Address, Token = token }, clock ?? TimeProvider.System);

    private static bool Verifies(byte[] privateKey, IReadOnlyList<PartnerPublicKey> keys)
        => new Ed25519SignatureVerifier().Verify(
            "msg_1", "1750000000", Body,
            StandardWebhookSigner.Sign("msg_1", "1750000000", Body, privateKey),
            keys.Select(k => k.PublicKey).ToList());

    [Fact]
    public async Task Seeded_keys_are_readable_with_the_receiver_token_and_verify_signatures()
    {
        var seeded = await _bao.SeedAsync("acme-read");
        var provider = CreateProvider(seeded.ReceiverToken);

        var keys = await provider.GetActiveKeysAsync("acme-read");

        var key = Assert.Single(keys);
        Assert.Equal(1, key.Version);
        Assert.True(await provider.IsRegisteredPartnerAsync("acme-read"));
        Assert.True(Verifies(seeded.KeyPair.PrivateKey, keys));
    }

    [Fact]
    public async Task Cache_expiry_picks_up_an_added_key_version_newest_first()
    {
        var clock = new FakeTimeProvider();
        var seeded = await _bao.SeedAsync("acme-rotate");
        var provider = CreateProvider(seeded.ReceiverToken, clock);

        Assert.Equal([1], (await provider.GetActiveKeysAsync("acme-rotate")).Select(k => k.Version));

        await _bao.WritePublicKeyVersionAsync("acme-rotate", Ed25519KeyPair.Generate().PublicKey);

        // Within the TTL the cached single version still serves.
        Assert.Equal([1], (await provider.GetActiveKeysAsync("acme-rotate")).Select(k => k.Version));

        clock.Advance(PastTtl);
        Assert.Equal([2, 1], (await provider.GetActiveKeysAsync("acme-rotate")).Select(k => k.Version));
    }

    [Fact]
    public async Task At_most_the_two_newest_active_versions_are_served()
    {
        var seeded = await _bao.SeedAsync("acme-cap");
        await _bao.WritePublicKeyVersionAsync("acme-cap", Ed25519KeyPair.Generate().PublicKey);
        await _bao.WritePublicKeyVersionAsync("acme-cap", Ed25519KeyPair.Generate().PublicKey);

        var keys = await CreateProvider(seeded.ReceiverToken).GetActiveKeysAsync("acme-cap");

        // Spec §4.5: a rotation overlap never has more than two active versions;
        // with three present only the newest two are served, newest first.
        Assert.Equal([3, 2], keys.Select(k => k.Version));
    }

    [Fact]
    public async Task Soft_deleted_version_stops_verifying_after_cache_expiry()
    {
        var clock = new FakeTimeProvider();
        var seeded = await _bao.SeedAsync("acme-revoke");
        var provider = CreateProvider(seeded.ReceiverToken, clock);

        Assert.True(Verifies(seeded.KeyPair.PrivateKey, await provider.GetActiveKeysAsync("acme-revoke")));

        // Revocation is a KV v2 soft delete: deletion_time set, data intact.
        await _bao.CreateRootClient().V1.Secrets.KeyValue.V2.DeleteSecretVersionsAsync(
            $"{OpenBaoOptions.DefaultPartnersPath}/acme-revoke", [1], mountPoint: OpenBaoOptions.DefaultMount);

        clock.Advance(PastTtl);
        Assert.Empty(await provider.GetActiveKeysAsync("acme-revoke"));
    }

    [Fact]
    public async Task Unknown_partners_are_negative_cached_until_the_refresh_cycle()
    {
        var clock = new FakeTimeProvider();
        var bootstrap = await _bao.SeedAsync("acme-existing");
        var provider = CreateProvider(bootstrap.ReceiverToken, clock);

        // Prime both caches while the partner does not exist.
        Assert.False(await provider.IsRegisteredPartnerAsync("acme-late"));
        Assert.Empty(await provider.GetActiveKeysAsync("acme-late"));

        await _bao.SeedAsync("acme-late");

        // Same answers inside the 60 s window — no per-request OpenBao lookup.
        Assert.False(await provider.IsRegisteredPartnerAsync("acme-late"));
        Assert.Empty(await provider.GetActiveKeysAsync("acme-late"));

        clock.Advance(PastTtl);
        Assert.True(await provider.IsRegisteredPartnerAsync("acme-late"));
        Assert.NotEmpty(await provider.GetActiveKeysAsync("acme-late"));
    }

    [Fact]
    public async Task Grammar_violating_partner_id_is_rejected_before_any_openbao_path_is_built()
    {
        var seeded = await _bao.SeedAsync("acme-grammar");
        var provider = CreateProvider(seeded.ReceiverToken);

        Assert.Empty(await provider.GetActiveKeysAsync("../sys"));
        Assert.False(await provider.IsRegisteredPartnerAsync("../sys"));
    }
}

/// <summary>Slice 2 definition of done: the receiver's seed-issued token cannot
/// read the sender path — the receiver holds no forgery-capable material
/// (ADR-0014).</summary>
[Collection(OpenBaoCollection.Name)]
public class SeedTokenScopeTests
{
    private readonly OpenBaoContainerFixture _bao;

    public SeedTokenScopeTests(OpenBaoContainerFixture bao)
    {
        _bao = bao;
    }

    [Fact]
    public async Task Receiver_token_cannot_read_the_sender_private_key_path()
    {
        var seeded = await _bao.SeedAsync("acme-scope");
        var receiverClient = _bao.CreateClient(seeded.ReceiverToken);
        var senderClient = _bao.CreateClient(seeded.SenderToken);
        var senderSecretPath = $"{SeedRunner.SenderPath}/acme-scope";

        // The sender path is exactly where the receiver must never reach.
        var forbidden = await Assert.ThrowsAsync<VaultApiException>(
            () => receiverClient.V1.Secrets.KeyValue.V2.ReadSecretAsync(senderSecretPath, mountPoint: OpenBaoOptions.DefaultMount));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.HttpStatusCode);

        // And the scopes are not symmetric accidents: the sender reads its own
        // path but cannot read partner public-key metadata.
        var senderSecret = await senderClient.V1.Secrets.KeyValue.V2.ReadSecretAsync(senderSecretPath, mountPoint: OpenBaoOptions.DefaultMount);
        Assert.True(senderSecret.Data.Data.ContainsKey(SeedRunner.PrivateKeyField));
        var senderForbidden = await Assert.ThrowsAsync<VaultApiException>(
            () => senderClient.V1.Secrets.KeyValue.V2.ReadSecretMetadataAsync(
                $"{OpenBaoOptions.DefaultPartnersPath}/acme-scope", mountPoint: OpenBaoOptions.DefaultMount));
        Assert.Equal(HttpStatusCode.Forbidden, senderForbidden.HttpStatusCode);

        // Seed outputs land compartmentalized per consumer: the receiver's
        // subdirectory never contains the sender's forgery-capable token.
        var receiverDir = Path.Combine(seeded.OutputDirectory, SeedRunner.ReceiverOutputSubdirectory);
        var senderDir = Path.Combine(seeded.OutputDirectory, SeedRunner.SenderOutputSubdirectory);
        Assert.True(File.Exists(Path.Combine(receiverDir, SeedRunner.ReceiverTokenFileName)));
        Assert.True(File.Exists(Path.Combine(receiverDir, SeedRunner.FixtureFileName)));
        Assert.True(File.Exists(Path.Combine(senderDir, SeedRunner.SenderTokenFileName)));
        Assert.False(File.Exists(Path.Combine(receiverDir, SeedRunner.SenderTokenFileName)));
    }
}
