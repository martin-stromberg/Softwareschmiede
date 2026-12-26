using System.Collections.Concurrent;

namespace Softwareschmiede.Orchestrator;

/// <summary>
/// Gesundheitszustand einer einzelnen benannten Komponente.
/// </summary>
public sealed class ComponentHealth
{
    /// <summary>Zeitpunkt (UTC), an dem die Komponente zuletzt nachweislich gesund arbeitete.</summary>
    public DateTime? LastHealthyUtc { get; set; }

    /// <summary>Zustand: starting | healthy | degraded.</summary>
    public string State { get; set; } = "starting";

    /// <summary>Letzte Fehlermeldung, falls der Zustand degraded ist.</summary>
    public string? LastError { get; set; }
}

/// <summary>
/// Minimales, erweiterbares Ebenen-/Komponentenmodell: benannte Komponenten mit
/// „zuletzt gesund"-Zeitstempel. Aktuell nur host und diary; später kommen u. a.
/// pull/mcp/acp/orchestrator hinzu — neue Komponenten einfach per Register() anmelden.
/// </summary>
public sealed class ComponentHealthRegistry
{
    private readonly ConcurrentDictionary<string, ComponentHealth> components = new(StringComparer.Ordinal);

    public void Register(string name) => components.GetOrAdd(name, _ => new ComponentHealth());

    public void MarkHealthy(string name)
    {
        var entry = components.GetOrAdd(name, _ => new ComponentHealth());
        lock (entry)
        {
            entry.LastHealthyUtc = DateTime.UtcNow;
            entry.State = "healthy";
            entry.LastError = null;
        }
    }

    public void MarkFailed(string name, string? error)
    {
        var entry = components.GetOrAdd(name, _ => new ComponentHealth());
        lock (entry)
        {
            entry.State = "degraded";
            entry.LastError = error;
        }
    }

    /// <summary>Thread-sichere Momentaufnahme für die health.json-Serialisierung.</summary>
    public Dictionary<string, ComponentHealth> Snapshot()
    {
        var snapshot = new Dictionary<string, ComponentHealth>(StringComparer.Ordinal);
        foreach (var (name, health) in components)
        {
            lock (health)
            {
                snapshot[name] = new ComponentHealth
                {
                    LastHealthyUtc = health.LastHealthyUtc,
                    State = health.State,
                    LastError = health.LastError,
                };
            }
        }

        return snapshot;
    }
}
