using Softwareschmiede.Orchestrator;
using Softwareschmiede.Orchestrator.Ingestion;
using Softwareschmiede.Orchestrator.Pull;
using Softwareschmiede.Orchestrator.Sessions;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<OperationsDiary>();
builder.Services.AddSingleton<ComponentHealthRegistry>();
builder.Services.AddSingleton<IngestionStore>();
builder.Services.AddHttpClient("scm-pull");
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<StatusHttpServer>();
builder.Services.AddHostedService<PullBackgroundService>();
builder.Services.AddHostedService<CanaryBackgroundService>();
builder.Services.AddHostedService<TruthReconciliationBackgroundService>();
builder.Services.AddHostedService<DiaryAlertForwarderService>();
builder.Services.AddHostedService<GateOperationsBackgroundService>();
builder.Services.AddSingleton<SimulatedBackendFactory>();
builder.Services.AddSingleton<SessionSupervisorBackgroundService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<SessionSupervisorBackgroundService>());
builder.Services.AddHostedService<SessionGeneratorBackgroundService>();

var host = builder.Build();
host.Run();
