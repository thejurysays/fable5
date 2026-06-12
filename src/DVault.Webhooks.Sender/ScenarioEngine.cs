using DVault.Webhooks.Shared;

namespace DVault.Webhooks.Sender;

/// <summary>
/// Slice-1 stub for the mock partner scenario engine (spec §4.3): in slice 8 it
/// plays valid and deliberately invalid signed webhooks against the receiver and
/// honors 429 Retry-After. For now it only proves the host wires up.
/// </summary>
public sealed class ScenarioEngine : BackgroundService
{
    private readonly ILogger<ScenarioEngine> _logger;

    public ScenarioEngine(ILogger<ScenarioEngine> logger)
    {
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Mock partner sender scaffold started; scenario engine arrives in slice 8.");
        await CancellationTasks.WaitUntilCancelledAsync(stoppingToken);
    }
}
