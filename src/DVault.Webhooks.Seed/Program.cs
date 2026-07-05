using DVault.Webhooks.Seed;

// One-shot seed host (design.md §1). Configuration is env-only: the root token
// must never appear in committed config or images (ADR-0014), and the compose
// file passes it to this container alone.
var rootToken = Environment.GetEnvironmentVariable("BAO_DEV_ROOT_TOKEN");
if (string.IsNullOrWhiteSpace(rootToken))
{
    Console.Error.WriteLine("seed: BAO_DEV_ROOT_TOKEN is not set.");
    return 1;
}

var options = new SeedOptions
{
    Address = Environment.GetEnvironmentVariable("OpenBao__Address") ?? "http://localhost:8200",
    RootToken = rootToken,
    OutputDirectory = Environment.GetEnvironmentVariable("Seed__OutputDirectory") ?? "/seed",
    PartnerId = Environment.GetEnvironmentVariable("Seed__PartnerId") ?? "acme-corp",
};

try
{
    var result = await new SeedRunner(options).RunAsync();
    // Progress only — never key material or tokens (CLAUDE.md: no secrets in logs).
    Console.WriteLine($"seed: partner '{result.PartnerId}' registered; scoped tokens and fixtures written to {options.OutputDirectory}.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"seed: failed — {ex.GetType().Name}: {ex.Message}");
    return 1;
}
