using Microsoft.Extensions.Logging;

namespace Softwareschmiede.Application.Services;

/// <summary>Flüchtige Host-Registry der Projekt-Orchestrierung. Sie kapselt genau die
/// Ein-Host-pro-Projekt-Serialisierung, den gemeinsamen Lauf-Abbruch der Host-Schleifen und
/// Momentaufnahmen/Entfernung der Host-Einträge. Die Zustandsprüfung für Pluginwechsel und
/// Quarantäne erfolgt unter derselben Sperre wie die Registrierung; Fachsequenzen (Ingest,
/// Restore, Pluginwechsel) bleiben beim Manager bzw. Übergangskoordinator.</summary>
internal sealed class ProjectOrchestrationHostRegistry
{
    private readonly ProjectOrchestrationPluginSwitchCoordinator _pluginSwitch;
    private readonly Func<Guid, ProjectOrchestrationSessionHost> _hostFactory;
    private readonly ILogger _logger;
    private readonly Dictionary<Guid, ProjectOrchestrationHostEntry> _hosts = [];
    private CancellationTokenSource? _run;
    private bool _drained;

    internal ProjectOrchestrationHostRegistry(
        ProjectOrchestrationPluginSwitchCoordinator pluginSwitch,
        Func<Guid, ProjectOrchestrationSessionHost> hostFactory,
        ILogger logger)
    {
        _pluginSwitch = pluginSwitch;
        _hostFactory = hostFactory;
        _logger = logger;
    }

    private object Sync => _pluginSwitch.Sync;

    internal int ActiveCount
    {
        get { lock (Sync) return _hosts.Count; }
    }

    /// <summary>Stellt unter der Registry-Sperre genau einen Host sicher. Während eines
    /// Pluginwechsels oder bei unbewiesener Alt-Host-Beendigung wird fail-closed kein neuer Host
    /// registriert; der Aufrufer entscheidet über Merkliste, Wiederholung oder fachliche Warnung.</summary>
    internal ProjectOrchestrationSessionHost? EnsureHost(Guid projectId, bool allowDuringPluginSwitch)
    {
        lock (Sync)
        {
            ObjectDisposedException.ThrowIf(_drained, this);
            if (!_pluginSwitch.MayCreateHost(projectId, allowDuringPluginSwitch))
            {
                if (_pluginSwitch.IsQuarantined(projectId))
                {
                    _logger.LogWarning("Ein Hoststart für Projekt {ProjektId} wird fail-closed verweigert, weil der vorherige Host nicht nachweisbar beendet wurde und quarantäniert ist.", projectId);
                }
                return null;
            }

            if (_hosts.TryGetValue(projectId, out var existing) && !existing.RunTask.IsCompleted)
                return existing.Host;

            // Genau ein Host je Projekt: Der Serialisierungspunkt ist diese Sperre; ein
            // verwaister Eintrag (abgeschlossene Schleife) wird ersetzt statt verdoppelt.
            existing?.Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _run ??= new CancellationTokenSource();
            var host = _hostFactory(projectId);
            var runTask = Task.Run(() => host.RunAsync(_run.Token));
            _hosts[projectId] = new ProjectOrchestrationHostEntry(host, runTask);
            _logger.LogInformation("Orchestrierungs-Host für Projekt {ProjektId} gestartet.", projectId);
            return host;
        }
    }

    /// <summary>Liefert eine Momentaufnahme aller registrierten Host-Einträge für den
    /// Watchdog — einschließlich solcher mit bereits abgeschlossener Schleife, damit deren
    /// verwaister Zustand erkennbar bleibt. Die Liste ist eine Kopie; Lebenszyklus-Entscheidungen
    /// trifft ausschließlich der Aufrufer außerhalb der Sperre.</summary>
    internal List<KeyValuePair<Guid, ProjectOrchestrationHostEntry>> GetEntrySnapshots()
    {
        lock (Sync)
        {
            return _hosts.ToList();
        }
    }

    internal bool TryGetActiveHost(Guid projectId, out ProjectOrchestrationSessionHost? host)
    {
        lock (Sync)
        {
            if (_hosts.TryGetValue(projectId, out var entry) && !entry.RunTask.IsCompleted)
            {
                host = entry.Host;
                return true;
            }
        }

        host = null;
        return false;
    }

    internal ProjectOrchestrationHostRuntimeSnapshot? GetRuntimeSnapshot(Guid projectId)
    {
        lock (Sync)
        {
            if (!_hosts.TryGetValue(projectId, out var entry) || entry.RunTask.IsCompleted)
                return null;
            var host = entry.Host;
            return new ProjectOrchestrationHostRuntimeSnapshot(
                host.CurrentSessionId,
                host.CurrentActivity,
                host.LastUnhandledError,
                host.ConsecutiveFailureCount,
                host.IsControlledCompletionRequested,
                host.UserToolingInventorySummary,
                host.ActivePluginId,
                host.ActivePluginDisplayName,
                host.BoundSessionPluginId,
                host.PluginRuntimeState);
        }
    }

    internal string? GetSessionId(Guid projectId)
    {
        lock (Sync)
        {
            return _hosts.TryGetValue(projectId, out var entry) ? entry.Host.CurrentSessionId : null;
        }
    }

    /// <summary>Entfernt unter der Registry-Sperre alle aktiven Hosts, die das Prädikat nicht
    /// erfüllen, und liefert sie als Momentaufnahme für die kontrollierte Beendigung zurück.</summary>
    internal List<KeyValuePair<Guid, ProjectOrchestrationHostEntry>> RemoveActiveHostsNotMatching(
        Func<ProjectOrchestrationSessionHost, bool> keepHost)
    {
        lock (Sync)
        {
            var affected = _hosts
                .Where(pair => !pair.Value.RunTask.IsCompleted && !keepHost(pair.Value.Host))
                .ToList();
            foreach (var pair in affected)
                _hosts.Remove(pair.Key);
            return affected;
        }
    }

    internal List<ProjectOrchestrationHostEntry> DrainAll()
    {
        lock (Sync)
        {
            _drained = true;
            var entries = _hosts.Values.ToList();
            _hosts.Clear();
            return entries;
        }
    }

    internal void CancelRun()
    {
        try { _run?.Cancel(); }
        catch (Exception) { }
    }

    internal void DisposeRun()
    {
        try { _run?.Dispose(); }
        catch (Exception) { }
    }
}
