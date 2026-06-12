namespace DVault.Webhooks.Shared.Signing;

/// <summary>
/// Standard Webhooks <c>v1a</c> (Ed25519) verification over
/// <c>{webhook-id}.{webhook-timestamp}.{raw_body}</c> (spec §4.3). Implementations
/// parse the space-delimited <c>webhook-signature</c> list, skip unknown scheme
/// prefixes, reject more than 4 <c>v1a</c> entries, and try every active key
/// version newest first — any one valid signature accepts (ADR-0011/0014).
/// </summary>
public interface ISignatureVerifier
{
    /// <summary>True iff any supplied signature verifies the signed content under
    /// any of the candidate public keys.</summary>
    bool Verify(string webhookId, string webhookTimestamp, ReadOnlySpan<byte> rawBody, string signatureHeader, IReadOnlyList<byte[]> candidatePublicKeys);
}

/// <summary>
/// Slice-1 stub: rejects everything (fail closed). The BouncyCastle Ed25519
/// implementation arrives in slice 2.
/// </summary>
public sealed class RejectAllSignatureVerifier : ISignatureVerifier
{
    public bool Verify(string webhookId, string webhookTimestamp, ReadOnlySpan<byte> rawBody, string signatureHeader, IReadOnlyList<byte[]> candidatePublicKeys)
        => false;
}
