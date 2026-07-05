using DVault.Webhooks.Shared.Audit;
using DVault.Webhooks.Shared.Keys;
using DVault.Webhooks.Shared.Queueing;
using DVault.Webhooks.Shared.Signing;
using DVault.Webhooks.Shared.Store;
using DVault.Webhooks.Shared.Throttling;

var builder = WebApplication.CreateBuilder(args);

// Slice-1 stubs; later slices swap in the real implementations (Redis, OpenBao
// key provider, file audit sink) without changing call sites. The OpenBao
// IPartnerKeyProvider exists (slice 2) but is wired here in slice 3 with the
// ingestion endpoint that consumes it.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPartnerKeyProvider, InMemoryPartnerKeyProvider>();
builder.Services.AddSingleton<ISignatureVerifier, Ed25519SignatureVerifier>();
builder.Services.AddSingleton<WebhookTimestampValidator>();
builder.Services.AddSingleton<IAuditSink, NoOpAuditSink>();
builder.Services.AddSingleton<IEventQueue, NoOpEventQueue>();
builder.Services.AddSingleton<IEventConsumer, NoOpEventConsumer>();
builder.Services.AddSingleton<IDeadLetterSink, NoOpDeadLetterSink>();
builder.Services.AddSingleton<IThrottleGate, AllowAllThrottleGate>();
builder.Services.AddSingleton<IAccessStore, InMemoryAccessStore>();

var app = builder.Build();

// Real Redis/OpenBao reachability checks arrive in slice 7 (spec §4.3).
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

app.Run();

// Exposes the implicit Program class to WebApplicationFactory in the unit tier.
public partial class Program;
