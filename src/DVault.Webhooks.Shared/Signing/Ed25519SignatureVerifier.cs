using Org.BouncyCastle.Math.EC.Rfc8032;

namespace DVault.Webhooks.Shared.Signing;

/// <summary>
/// BouncyCastle Ed25519 implementation of <see cref="ISignatureVerifier"/>
/// (ADR-0011). Fail closed: every parse anomaly in the attacker-controlled
/// header returns false rather than throwing; more than 4 <c>v1a</c> entries
/// rejects the whole request even if one of them is valid (ADR-0014 — caps
/// verification work; a legitimate rotation overlap never needs more than 2).
/// </summary>
public sealed class Ed25519SignatureVerifier : ISignatureVerifier
{
    /// <summary>Spec §4.3: at most 4 <c>v1a</c> entries per request.</summary>
    public const int MaxV1aEntries = 4;

    private const int SignatureLength = 64;
    private const int PublicKeyLength = 32;

    public bool Verify(string webhookId, string webhookTimestamp, ReadOnlySpan<byte> rawBody, string signatureHeader, IReadOnlyList<byte[]> candidatePublicKeys)
    {
        if (string.IsNullOrWhiteSpace(signatureHeader) || candidatePublicKeys.Count == 0)
        {
            return false;
        }

        // Defense in depth (same standard as the key provider's internal grammar
        // check): a '.' in either header would make the dot-joined signed content
        // ambiguous — one valid signature could cover several (id, ts, body)
        // interpretations (spec §4.6). The endpoint enforces the full grammars;
        // the crypto boundary must not depend on that.
        if (webhookId.Length == 0 || webhookId.Contains('.') || webhookTimestamp.Contains('.'))
        {
            return false;
        }

        var signatures = new List<byte[]>();
        var v1aEntries = 0;
        foreach (var entry in signatureHeader.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = entry.IndexOf(',');
            if (separator < 0 || entry[..separator] != StandardWebhookSigner.Scheme)
            {
                continue; // Unknown scheme prefix or malformed entry: skipped, not an error (spec §4.6).
            }

            if (++v1aEntries > MaxV1aEntries)
            {
                return false;
            }

            if (TryDecodeSignature(entry[(separator + 1)..], out var signature))
            {
                signatures.Add(signature);
            }
        }

        if (signatures.Count == 0)
        {
            return false;
        }

        var content = StandardWebhookSigner.SignedContent(webhookId, webhookTimestamp, rawBody);

        // Candidate keys arrive newest first (IPartnerKeyProvider contract);
        // any one valid signature under any active version accepts (spec §4.3).
        foreach (var publicKey in candidatePublicKeys)
        {
            if (publicKey is not { Length: PublicKeyLength })
            {
                continue;
            }

            foreach (var signature in signatures)
            {
                if (Ed25519.Verify(signature, 0, publicKey, 0, content, 0, content.Length))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryDecodeSignature(string base64, out byte[] signature)
    {
        var buffer = new byte[SignatureLength];
        if (Convert.TryFromBase64String(base64, buffer, out var written) && written == SignatureLength)
        {
            signature = buffer;
            return true;
        }

        signature = [];
        return false;
    }
}
