using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace DVault.Webhooks.Shared.Signing;

/// <summary>
/// An Ed25519 keypair as raw 32-byte keys, with PEM conversion for the OpenBao
/// KV v2 storage format (ADR-0010: public keys are stored as PEM). Raw bytes are
/// what the signer and verifier consume; PEM exists only at the store boundary.
/// </summary>
public sealed record Ed25519KeyPair(byte[] PublicKey, byte[] PrivateKey)
{
    public static Ed25519KeyPair Generate()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        return new Ed25519KeyPair(
            ((Ed25519PublicKeyParameters)pair.Public).GetEncoded(),
            ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded());
    }

    /// <summary>SubjectPublicKeyInfo PEM (<c>-----BEGIN PUBLIC KEY-----</c>).</summary>
    public static string EncodePublicKeyPem(byte[] publicKey)
        => WrapPem("PUBLIC KEY", SubjectPublicKeyInfoFactory
            .CreateSubjectPublicKeyInfo(new Ed25519PublicKeyParameters(publicKey, 0))
            .GetDerEncoded());

    /// <summary>PKCS#8 PEM (<c>-----BEGIN PRIVATE KEY-----</c>).</summary>
    public static string EncodePrivateKeyPem(byte[] privateKey)
        => WrapPem("PRIVATE KEY", PrivateKeyInfoFactory
            .CreatePrivateKeyInfo(new Ed25519PrivateKeyParameters(privateKey, 0))
            .GetDerEncoded());

    /// <summary>Raw 32-byte public key from SubjectPublicKeyInfo PEM. Throws on
    /// anything that is not a well-formed Ed25519 public key.</summary>
    public static byte[] DecodePublicKeyPem(string pem)
        => PublicKeyFactory.CreateKey(UnwrapPem("PUBLIC KEY", pem)) is Ed25519PublicKeyParameters key
            ? key.GetEncoded()
            : throw new InvalidOperationException("PEM does not contain an Ed25519 public key.");

    /// <summary>Raw 32-byte private key from PKCS#8 PEM.</summary>
    public static byte[] DecodePrivateKeyPem(string pem)
        => PrivateKeyFactory.CreateKey(UnwrapPem("PRIVATE KEY", pem)) is Ed25519PrivateKeyParameters key
            ? key.GetEncoded()
            : throw new InvalidOperationException("PEM does not contain an Ed25519 private key.");

    // PEM framing via the platform API (System.Security.Cryptography.PemEncoding)
    // rather than hand-rolled string surgery: Find() is a real parser and lets us
    // reject mislabeled input instead of silently accepting it.
    private static string WrapPem(string label, byte[] der)
        => new(PemEncoding.Write(label, der));

    private static byte[] UnwrapPem(string label, string pem)
    {
        var fields = PemEncoding.Find(pem);
        return pem.AsSpan()[fields.Label].SequenceEqual(label)
            ? Convert.FromBase64String(pem[fields.Base64Data])
            : throw new InvalidOperationException($"PEM does not carry the expected '{label}' label.");
    }
}
