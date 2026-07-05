using System.Text;
using DVault.Webhooks.Shared.Keys;
using DVault.Webhooks.Shared.Signing;

namespace DVault.Webhooks.Tests.Unit;

/// <summary>Slice 2 definition of done (design.md): sign/verify round-trip,
/// multi-signature acceptance, unknown-prefix skipping, the >4-entry rejection,
/// and newest-first multi-version verification.</summary>
public class SignatureVerifierTests
{
    private const string WebhookId = "msg_2b3c4d";
    private const string Timestamp = "1750000000";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"id":"msg_2b3c4d","type":"user.deprovisioned"}""");

    private readonly Ed25519SignatureVerifier _verifier = new();
    private readonly Ed25519KeyPair _key = Ed25519KeyPair.Generate();

    private string SignWith(byte[] privateKey, string webhookId = WebhookId, string timestamp = Timestamp)
        => StandardWebhookSigner.Sign(webhookId, timestamp, Body, privateKey);

    [Fact]
    public void Sign_verify_round_trip_accepts()
    {
        var header = SignWith(_key.PrivateKey);

        Assert.True(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Fact]
    public void Signature_over_different_content_rejects()
    {
        var header = SignWith(_key.PrivateKey, webhookId: "msg_other");

        Assert.False(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Fact]
    public void One_valid_signature_among_several_invalid_accepts()
    {
        var wrongKey = Ed25519KeyPair.Generate();
        var header = string.Join(' ',
            SignWith(wrongKey.PrivateKey),
            SignWith(_key.PrivateKey),
            SignWith(wrongKey.PrivateKey, timestamp: "1"));

        Assert.True(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Fact]
    public void Unknown_scheme_prefixes_are_skipped_not_errors()
    {
        var header = $"v1,bm90LWEtc2lnbmF0dXJl {SignWith(_key.PrivateKey)} v2a,????";

        Assert.True(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Fact]
    public void More_than_four_v1a_entries_rejects_even_with_a_valid_one()
    {
        var valid = SignWith(_key.PrivateKey);
        var filler = SignWith(Ed25519KeyPair.Generate().PrivateKey);
        var header = string.Join(' ', valid, filler, filler, filler, filler);

        Assert.False(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Fact]
    public void Exactly_four_v1a_entries_is_allowed()
    {
        var valid = SignWith(_key.PrivateKey);
        var filler = SignWith(Ed25519KeyPair.Generate().PrivateKey);
        var header = string.Join(' ', filler, filler, filler, valid);

        Assert.True(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("v1a")]                       // no comma
    [InlineData("v1a,")]                      // empty signature
    [InlineData("v1a,not-base64!!!")]         // malformed base64
    [InlineData("v1a,c2hvcnQ=")]              // wrong length
    public void Malformed_headers_reject_without_throwing(string header)
    {
        Assert.False(_verifier.Verify(WebhookId, Timestamp, Body, header, [_key.PublicKey]));
    }

    [Fact]
    public void Dotted_id_or_timestamp_rejects_even_with_a_valid_signature()
    {
        // A '.' would shift the boundaries of the dot-joined signed content,
        // letting one signature cover several (id, ts, body) readings (§4.6).
        var dottedId = $"{WebhookId}.{Timestamp}";
        var header = SignWith(_key.PrivateKey, webhookId: dottedId);

        Assert.False(_verifier.Verify(dottedId, Timestamp, Body, header, [_key.PublicKey]));
        Assert.False(_verifier.Verify(WebhookId, $"{Timestamp}.0", Body,
            SignWith(_key.PrivateKey, timestamp: $"{Timestamp}.0"), [_key.PublicKey]));
    }

    [Fact]
    public void No_candidate_keys_rejects()
    {
        var header = SignWith(_key.PrivateKey);

        Assert.False(_verifier.Verify(WebhookId, Timestamp, Body, header, []));
    }

    [Fact]
    public void Old_key_version_still_verifies_during_rotation_overlap()
    {
        // Two active versions, newest first (spec §4.5): a signature under the
        // older version must keep verifying until that version is removed.
        var oldKey = Ed25519KeyPair.Generate();
        var newKey = Ed25519KeyPair.Generate();

        var header = SignWith(oldKey.PrivateKey);

        Assert.True(_verifier.Verify(WebhookId, Timestamp, Body, header,
            [newKey.PublicKey, oldKey.PublicKey]));
    }

    [Fact]
    public async Task In_memory_provider_serves_keys_newest_first()
    {
        // The IPartnerKeyProvider ordering contract the verifier relies on;
        // the OpenBao provider's ordering is covered in the integration tier.
        var provider = new InMemoryPartnerKeyProvider();
        provider.SetKeys("acme-corp",
            new PartnerPublicKey(1, _key.PublicKey),
            new PartnerPublicKey(2, _key.PublicKey));

        var candidates = await provider.GetActiveKeysAsync("acme-corp");

        Assert.Equal([2, 1], candidates.Select(k => k.Version));
    }

    [Fact]
    public void Pem_round_trip_preserves_raw_keys()
    {
        var publicPem = Ed25519KeyPair.EncodePublicKeyPem(_key.PublicKey);
        var privatePem = Ed25519KeyPair.EncodePrivateKeyPem(_key.PrivateKey);

        Assert.Equal(_key.PublicKey, Ed25519KeyPair.DecodePublicKeyPem(publicPem));
        Assert.Equal(_key.PrivateKey, Ed25519KeyPair.DecodePrivateKeyPem(privatePem));
    }
}
