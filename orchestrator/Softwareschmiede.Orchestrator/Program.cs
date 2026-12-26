using Softwareschmiede.Orchestrator;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<OperationsDiary>();
builder.Services.AddSingleton<ComponentHealthRegistry>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<StatusHttpServer>();

var host = builder.Build();
host.Run();
