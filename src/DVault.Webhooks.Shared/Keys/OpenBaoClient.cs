using VaultSharp;
using VaultSharp.V1.AuthMethods.Token;

namespace DVault.Webhooks.Shared.Keys;

/// <summary>
/// The one place a token-authenticated VaultSharp client is constructed —
/// provider, seed, and test fixtures all come through here, and slice 8's
/// sender will too.
/// </summary>
public static class OpenBaoClient
{
    public static IVaultClient Create(string address, string token)
        => new VaultClient(new VaultClientSettings(address, new TokenAuthMethodInfo(token)));

    /// <summary>Resolves the token from <see cref="OpenBaoOptions"/>: a literal
    /// value (tests) or a token file written by the seed (compose services).</summary>
    public static IVaultClient Create(OpenBaoOptions options)
        => Create(options.Address, options.Token
            ?? (options.TokenFilePath is { } path ? File.ReadAllText(path).Trim() : null)
            ?? throw new InvalidOperationException("OpenBao token is not configured (Token or TokenFilePath)."));
}
