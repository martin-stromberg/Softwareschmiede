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
        ProjectOrchestrationSessionHost? replacedHost = null;
        ProjectOrchestrationSessionHost host;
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

            if (existing?.Host.HasUnprovenTeardowns == true)
            {
                // Diese Lage sollte durch die hostinterne Beendigungs-Quarantäne nicht entstehen:
                // Ein Host endet bei unbewiesenem Teardown gar nicht. Sie wird dennoch fail-closed
                // behandelt, damit auch ein fehlerhafter/abgebrochener Endpfad niemals zwei logisch
                // parallele Agenten desselben Projekts erzeugt.
                _logger.LogError("Der Ersatzstart für Projekt {ProjektId} wird fail-closed verweigert, weil der beendete Vorgängerhost noch unbewiesene Teardown-Referenzen trägt.", projectId);
                return null;
            }

            // Genau ein Host je Projekt: Der Serialisierungspunkt ist diese Sperre; ein
            // verwaister Eintrag (abgeschlossene Schleife) wird atomar ersetzt. Die eigentliche
            // Entsorgung läuft dagegen außerhalb der zentralen Sperre asynchron — ein schwieriger
            // Alt-Teardown darf Hoststarts und Ingest-Prüfungen aller anderen Projekte nicht
            // sekundenlang blockieren.
            var inheritedWatchdogAbortCount = existing?.Host.WatchdogAbortCount ?? 0;
            replacedHost = existing?.Host;
            _run ??= new CancellationTokenSource();
            host = _hostFactory(projectId);
            // Der Ersatzhost ist ein neuer Objekt-Lebenszyklus, aber keine neue fachliche
            // Erfolgsbilanz: watchdog-erkannte Dauerblockaden des Vorgängers bleiben für die
            // Kontinuitätseskalation erhalten, bis erstmals wieder ein fachlicher Schritt
            // nachweisbar quittiert wurde.
            host.InheritWatchdogAbortCount(inheritedWatchdogAbortCount);
            var runTask = Task.Run(() => host.RunAsync(_run.Token));
            // Defense-in-depth: Die Host-Schleife kapselt ihre Fehler selbst vollständig. Entkommt
            // dennoch eine Ausnahme (z. B. durch einen künftigen Fehler im äußersten Abschlusspfad),
            // wird sie hier zuverlässig beobachtet statt als unobserved task exception zu enden.
            // Die fachliche Wiederbelebung bleibt unabhängig davon über RunTask.IsCompleted erkennbar.
            _ = runTask.ContinueWith(
                static (faulted, state) =>
                {
                    var (logger, faultedProjectId) = ((ILogger, Guid))state!;
                    logger.LogError(faulted.Exception, "Die Orchestrierungs-Host-Schleife für Projekt {ProjektId} endete mit einer nicht intern behandelten Ausnahme; der Watchdog behandelt den abgeschlossenen Host als fehlerhaft.", faultedProjectId);
                    _ = faulted.Exception;
                },
                (_logger, projectId),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            _hosts[projectId] = new ProjectOrchestrationHostEntry(host, runTask);
            _logger.LogInformation("Orchestrierungs-Host für Projekt {ProjektId} gestartet.", projectId);
        }

        if (replacedHost is not null)
            DisposeReplacedHostOutsideRegistryLockAsync(replacedHost, projectId);
        return host;
    }

    private void DisposeReplacedHostOutsideRegistryLockAsync(ProjectOrchestrationSessionHost host, Guid projectId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await host.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Die nachträgliche Entsorgung des ersetzten Orchestrierungs-Hosts für Projekt {ProjektId} ist fehlgeschlagen.", projectId);
            }
        }, CancellationToken.None);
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
                host.PluginRuntimeState,
                host.IsTurnInProgress,
                host.IdenticalFailureEscalationCount,
                host.SessionPathPollutionEntries.Count == 0 ? null : host.SessionPathPollutionEntries);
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
