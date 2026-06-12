using DVault.Webhooks.Sender;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<ScenarioEngine>();

var host = builder.Build();
host.Run();
