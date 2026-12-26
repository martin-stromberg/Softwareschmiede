using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Softwareschmiede.Orchestrator;

/// <summary>
/// Herzschlag-Worker des Orchestrator-Gerüsts. Schreibt alle 10 Sekunden den flüchtigen
/// Momentzustand nach health.json und belegt die Langzeitereignisse (start, stop, alive,
/// heartbeat-failure) append-only im Betriebstagebuch. Das alive-Intervall ist bewusst
/// unabhängig vom 10-s-Heartbeat konfigurierbar (Default 5 min): das Tagebuch ist die
/// durable Langzeitbelegquelle, health.json nur der Momentzustand.
/// </summary>
public class Worker(
    ILogger<Worker> logger,
    IConfiguration configuration,
    OperationsDiary diary,
    ComponentHealthRegistry components) : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly string AssemblyVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unbekannt";
    private static readonly string StatusDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Softwareschmiede.Orchestrator",
        "status");
    private static readonly string HealthFilePath = Path.Combine(StatusDirectory, "health.json");

    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private DateTime lastAliveUtc = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        components.Register("host");
        components.Register("diary");

        var aliveInterval = TimeSpan.FromMinutes(configuration.GetValue("Orchestrator:AliveIntervalMinutes", 5));

        WriteDiary("info", "host", "start", new { pid = Environment.ProcessId, version = AssemblyVersion });
        logger.LogInformation("Orchestrator-Geruest gestartet. Health-Datei: {HealthFilePath}", HealthFilePath);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await WriteHeartbeatAsync(stoppingToken);

                if (DateTime.UtcNow - lastAliveUtc >= aliveInterval)
                {
                    WriteDiary("info", "host", "alive", new
                    {
                        pid = Environment.ProcessId,
                        uptimeSeconds = (long)uptime.Elapsed.TotalSeconds,
                    });
                    lastAliveUtc = DateTime.UtcNow;
                }

                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Orchestrator-Geruest wird ordnungsgemaess beendet.");
        }

        WriteDiary("info", "host", "stop", new { pid = Environment.ProcessId, graceful = true });
    }

    /// <summary>Schreibt einen Tagebucheintrag und spiegelt den diary-Komponentenzustand.</summary>
    private void WriteDiary(string level, string component, string eventName, object? data)
    {
        if (diary.TryWrite(level, component, eventName, data, out var error))
        {
            components.MarkHealthy("diary");
        }
        else
        {
            // Der Tagebuchfehler kann nicht selbst im Tagebuch stehen — nur Komponentenzustand + Log.
            components.MarkFailed("diary", error);
            logger.LogError("Tagebuch konnte nicht geschrieben werden: {Error}", error);
        }
    }

    private async Task WriteHeartbeatAsync(CancellationToken stoppingToken)
    {
        var now = DateTime.UtcNow;
        var componentSnapshot = components.Snapshot();
        var heartbeat = new
        {
            timestampUtc = now,
            pid = Environment.ProcessId,
            uptimeSeconds = (long)uptime.Elapsed.TotalSeconds,
            state = "running",
            version = AssemblyVersion,
            components = componentSnapshot.ToDictionary(
                pair => pair.Key,
                pair => new
                {
                    lastHealthyUtc = pair.Value.LastHealthyUtc,
                    state = pair.Value.State,
                    lastError = pair.Value.LastError,
                },
                StringComparer.Ordinal),
        };

        try
        {
            Directory.CreateDirectory(StatusDirectory);
            var json = JsonSerializer.Serialize(heartbeat, SerializerOptions);
            await File.WriteAllTextAsync(HealthFilePath, json, stoppingToken);
            components.MarkHealthy("host");

            logger.LogInformation(
                "Heartbeat geschrieben: {HealthFilePath} (PID {ProcessId}, Uptime {UptimeSeconds}s, State {State})",
                HealthFilePath,
                heartbeat.pid,
                heartbeat.uptimeSeconds,
                heartbeat.state);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            components.MarkFailed("host", ex.Message);
            WriteDiary("error", "host", "heartbeat-failure", new { error = ex.Message });
            logger.LogError("Heartbeat konnte nicht geschrieben werden: {Message}", ex.Message);
        }
    }
}
