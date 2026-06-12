using System.Diagnostics;
using System.Security.Cryptography;

namespace DVault.Webhooks.Tests.E2E;

/// <summary>
/// Boots the full Docker Compose stack for the E2E tier and tears it down
/// afterwards — the one-command harness of ADR-0009. Secrets policy (ADR-0014):
/// the variable list comes from .env.example (the single source of truth); any
/// key missing from the gitignored .env is filled with a random value so the
/// suite stays non-interactive. Nothing secret is committed or baked into
/// compose files.
/// </summary>
public sealed class ComposeStackFixture : IAsyncLifetime
{
    private static readonly TimeSpan ComposeTimeout = TimeSpan.FromMinutes(10);

    public string RepoRoot { get; } = FindRepoRoot();

    public Uri ReceiverBaseAddress { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        EnsureEnvFile();
        await RunComposeAsync("up --build --wait");

        // The compose file owns the published port; ask it rather than hardcoding.
        var endpoint = (await RunComposeAsync("port receiver 8080")).Trim();
        var hostPort = endpoint[(endpoint.LastIndexOf(':') + 1)..];
        ReceiverBaseAddress = new Uri($"http://localhost:{hostPort}");
    }

    public async Task DisposeAsync()
    {
        await RunComposeAsync("down -v");
    }

    private void EnsureEnvFile()
    {
        var examplePath = Path.Combine(RepoRoot, ".env.example");
        var envPath = Path.Combine(RepoRoot, ".env");

        var requiredKeys = File.ReadAllLines(examplePath)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .Select(l => l.Split('=', 2)[0].Trim())
            .ToList();

        var existing = File.Exists(envPath) ? File.ReadAllLines(envPath).ToList() : new List<string>();
        var presentKeys = existing
            .Where(l => l.Contains('='))
            .Select(l => l.Split('=', 2)[0].Trim())
            .ToHashSet();

        var missing = requiredKeys.Where(k => !presentKeys.Contains(k))
            .Select(k => $"{k}={RandomSecret()}")
            .ToList();
        if (missing.Count > 0)
        {
            File.WriteAllLines(envPath, existing.Concat(missing));
        }
    }

    private static string RandomSecret()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    private async Task<string> RunComposeAsync(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "docker",
            Arguments = $"compose {arguments}",
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Failed to start docker compose.");

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(ComposeTimeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Don't orphan a hung compose invocation (e.g. a stuck image build).
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException(
                $"docker compose {arguments} timed out after {ComposeTimeout}.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"docker compose {arguments} exited {process.ExitCode}.\n{await stdout}\n{await stderr}");
        }

        return await stdout;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("docker-compose.yml not found in any parent directory.");
    }
}
