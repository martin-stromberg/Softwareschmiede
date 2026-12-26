using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace Softwareschmiede.Orchestrator;

public class Worker(ILogger<Worker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private static readonly string AssemblyVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unbekannt";
    private static readonly string StatusDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Softwareschmiede.Orchestrator",
        "status");
    private static readonly string HealthFilePath = Path.Combine(StatusDirectory, "health.json");

    private readonly Stopwatch uptime = Stopwatch.StartNew();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Orchestrator-Geruest gestartet. Health-Datei: {HealthFilePath}", HealthFilePath);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await WriteHeartbeatAsync(stoppingToken);
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Orchestrator-Geruest wird ordnungsgemaess beendet.");
        }
    }

    private async Task WriteHeartbeatAsync(CancellationToken stoppingToken)
    {
        var heartbeat = new
        {
            timestampUtc = DateTime.UtcNow,
            pid = Environment.ProcessId,
            uptimeSeconds = (long)uptime.Elapsed.TotalSeconds,
            state = "running",
            version = AssemblyVersion,
        };

        Directory.CreateDirectory(StatusDirectory);
        var json = JsonSerializer.Serialize(heartbeat, SerializerOptions);
        await File.WriteAllTextAsync(HealthFilePath, json, stoppingToken);

        logger.LogInformation(
            "Heartbeat geschrieben: {HealthFilePath} (PID {ProcessId}, Uptime {UptimeSeconds}s, State {State})",
            HealthFilePath,
            heartbeat.pid,
            heartbeat.uptimeSeconds,
            heartbeat.state);
    }
}
