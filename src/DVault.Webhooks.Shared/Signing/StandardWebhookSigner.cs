using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace DVault.Webhooks.Shared.Signing;

/// <summary>
/// Standard Webhooks <c>v1a</c> signing over
/// <c>{webhook-id}.{webhook-timestamp}.{raw_body}</c> (spec §4.3, ADR-0011).
/// Used by the test suites now and by the seed/sender sides later; the receiver
/// never holds private keys (ADR-0014).
/// </summary>
public static class StandardWebhookSigner
{
    public const string Scheme = "v1a";

    /// <summary>One <c>v1a,&lt;base64 signature&gt;</c> entry for the
    /// <c>webhook-signature</c> header.</summary>
    public static string Sign(string webhookId, string webhookTimestamp, ReadOnlySpan<byte> rawBody, byte[] privateKey)
    {
        var content = SignedContent(webhookId, webhookTimestamp, rawBody);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(privateKey, 0));
        signer.BlockUpdate(content, 0, content.Length);
        return $"{Scheme},{Convert.ToBase64String(signer.GenerateSignature())}";
    }

    /// <summary>The dot-joined signed content bytes. The body is included as raw
    /// bytes, never re-encoded — payloads may legitimately contain <c>.</c> and
    /// unicode (spec §4.6); the header grammars exclude <c>.</c> so the joins are
    /// unambiguous.</summary>
    public static byte[] SignedContent(string webhookId, string webhookTimestamp, ReadOnlySpan<byte> rawBody)
    {
        var prefix = Encoding.UTF8.GetBytes($"{webhookId}.{webhookTimestamp}.");
        var content = new byte[prefix.Length + rawBody.Length];
        prefix.CopyTo(content, 0);
        rawBody.CopyTo(content.AsSpan(prefix.Length));
        return content;
    }
}
