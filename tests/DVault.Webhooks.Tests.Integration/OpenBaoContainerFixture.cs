using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DVault.Webhooks.Seed;
using DVault.Webhooks.Shared.Keys;
using DVault.Webhooks.Shared.Signing;
using VaultSharp;

namespace DVault.Webhooks.Tests.Integration;

/// <summary>
/// Fixture-managed OpenBao dev-mode container for the integration tier
/// (ADR-0016) — the same pattern as <see cref="RedisContainerFixture"/>. One
/// container serves every test in the OpenBao collection; tests isolate by
/// partner id and by constructing their own provider instances.
/// </summary>
public sealed class OpenBaoContainerFixture : IAsyncLifetime
{
    public const string RootToken = "integration-test-root-token";

    /// <summary>Keep in step with the openbao image in docker-compose.yml — the
    /// integration tier exists to validate against the demo stack's OpenBao.</summary>
    public const string Image = "openbao/openbao:2";

    private readonly IContainer _container = new ContainerBuilder(Image)
        .WithCommand("server", "-dev")
        .WithEnvironment("BAO_DEV_ROOT_TOKEN_ID", RootToken)
        .WithEnvironment("BAO_DEV_LISTEN_ADDRESS", "0.0.0.0:8200")
        .WithPortBinding(8200, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(8200).ForPath("/v1/sys/health")))
        .Build();

    public string Address => $"http://{_container.Hostname}:{_container.GetMappedPublicPort(8200)}";

    public IVaultClient CreateClient(string token) => OpenBaoClient.Create(Address, token);

    /// <summary>Root-token client — the tests' stand-in for the seed's admin
    /// role (writing key versions, soft-deleting for revocation).</summary>
    public IVaultClient CreateRootClient() => CreateClient(RootToken);

    /// <summary>Runs the real registration ceremony against this container,
    /// with a throwaway output directory.</summary>
    public Task<SeedResult> SeedAsync(string partnerId)
        => new SeedRunner(new SeedOptions
        {
            Address = Address,
            RootToken = RootToken,
            OutputDirectory = Directory.CreateTempSubdirectory("dvault-seed-").FullName,
            PartnerId = partnerId,
        }).RunAsync();

    /// <summary>Control-plane rotation: writes one more public-key version for
    /// an already-seeded partner.</summary>
    public Task WritePublicKeyVersionAsync(string partnerId, byte[] publicKey)
        => CreateRootClient().V1.Secrets.KeyValue.V2.WriteSecretAsync(
            $"{OpenBaoOptions.DefaultPartnersPath}/{partnerId}",
            new Dictionary<string, object> { [OpenBaoPartnerKeyProvider.PublicKeyField] = Ed25519KeyPair.EncodePublicKeyPem(publicKey) },
            mountPoint: OpenBaoOptions.DefaultMount);

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition(Name)]
public sealed class OpenBaoCollection : ICollectionFixture<OpenBaoContainerFixture>
{
    public const string Name = "OpenBao";
}
