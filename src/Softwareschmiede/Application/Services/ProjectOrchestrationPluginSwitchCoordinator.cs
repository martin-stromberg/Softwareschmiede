namespace Softwareschmiede.Application.Services;

/// <summary>Flüchtige Laufzeitinformation eines Hosts in der projektbezogenen Serialisierung.</summary>
internal sealed class ProjectOrchestrationHostEntry(ProjectOrchestrationSessionHost host, Task runTask)
{
    public ProjectOrchestrationSessionHost Host { get; } = host;
    public Task RunTask { get; } = runTask;
}

/// <summary>Verständliche geheimnisfreie Diagnose eines projektbezogen quarantänierten
/// Orchestrierungs-Hosts. Die Quarantäne bedeutet: Ein Alt-Host konnte nicht nachweisbar beendet
/// werden; für dasselbe Projekt darf deshalb kein neuer Host entstehen, solange das Ende nicht
/// nachträglich bewiesen ist.</summary>
/// <param name="ProjectId">Die betroffene Projekt-ID.</param>
/// <param name="Outcome">Der geheimnisfreie ursprüngliche Beendigungsausgang.</param>
/// <param name="SinceUtc">Beginn der Quarantäne.</param>
public sealed record ProjectOrchestrationQuarantineSnapshot(Guid ProjectId, string Outcome, DateTimeOffset SinceUtc);

/// <summary>Quarantänisierter Alt-Host eines Pluginwechsels.</summary>
internal sealed class ProjectOrchestrationQuarantinedHost(
    Guid projectId,
    ProjectOrchestrationHostEntry entry,
    string outcome,
    DateTimeOffset sinceUtc)
{
    public Guid ProjectId { get; } = projectId;
    public ProjectOrchestrationHostEntry Entry { get; } = entry;
    public string Outcome { get; } = outcome;
    public DateTimeOffset SinceUtc { get; } = sinceUtc;

    /// <summary>Anzahl der bereits ausgeführten nachträglichen Nachweis-Wiederholungen
    /// (Backoff-Zähler des Quarantäne-Reapers).</summary>
    public int EvidenceRetryCount;

    /// <summary>Frühester Zeitpunkt der nächsten zulässigen Nachweis-Wiederholung.</summary>
    public DateTimeOffset NextEvidenceRetryUtc = sinceUtc;
}

/// <summary>Kohärente Zustandsmaschine des Pluginwechsels: Übergangszustand, Merkliste
/// unterdrückter Ingest-Benachrichtigungen, Beendigungsprotokoll und projektbezogene Quarantäne
/// nicht nachweisbar beendeter Alt-Hosts. Der Manager besitzt weiterhin Host-Erzeugung und
/// Persistenz; diese Komponente ist die einzige Autorität dafür, ob ein Projekt während oder nach
/// eines Übergangs erneut gestartet werden darf. Alle relevanten Prüfungen erfolgen unter dem
/// gemeinsamen <see cref="Sync"/>-Abschnitt, der auch die Host-Registrierung schützt.</summary>
internal sealed class ProjectOrchestrationPluginSwitchCoordinator
{
    private readonly object _sync = new();
    private readonly HashSet<Guid> _suppressedIngestProjectIds = [];
    private readonly List<(Guid ProjectId, string Outcome)> _terminatedSwitchProjects = [];
    private readonly Dictionary<Guid, ProjectOrchestrationQuarantinedHost> _quarantinedHosts = [];
    private OrchestrationPluginSwitchState _state = OrchestrationPluginSwitchState.Stable;
    private string? _targetPluginId;

    /// <summary>Gemeinsamer Serialisierungspunkt mit der Host-Registry des Managers.</summary>
    internal object Sync => _sync;

    internal OrchestrationPluginSwitchState State
    {
        get { lock (_sync) return _state; }
    }

    internal string? TargetPluginId
    {
        get { lock (_sync) return _targetPluginId; }
    }

    internal bool IsInProgress
    {
        get { lock (_sync) return _state != OrchestrationPluginSwitchState.Stable; }
    }

    internal void Begin(string targetPluginId)
    {
        lock (_sync)
        {
            if (_state != OrchestrationPluginSwitchState.Stable)
                throw new InvalidOperationException("Es läuft bereits ein Pluginwechsel; parallele Übergänge sind ausgeschlossen.");
            _state = OrchestrationPluginSwitchState.SwitchRequested;
            _targetPluginId = targetPluginId;
            _suppressedIngestProjectIds.Clear();
            _terminatedSwitchProjects.Clear();
            _state = OrchestrationPluginSwitchState.TerminatingOldSessions;
        }
    }

    internal void BeginCommitSelection()
    {
        lock (_sync)
        {
            if (_state == OrchestrationPluginSwitchState.Stable)
                throw new InvalidOperationException("Es liegt kein aktiver Pluginwechsel vor, der abgeschlossen werden könnte.");
            _state = OrchestrationPluginSwitchState.CommitSelection;
        }
    }

    internal void BeginRebuildPending()
    {
        lock (_sync)
        {
            _state = OrchestrationPluginSwitchState.RebuildPending;
        }
    }

    internal string? Complete()
    {
        lock (_sync)
        {
            var target = _targetPluginId;
            _state = OrchestrationPluginSwitchState.Stable;
            _targetPluginId = null;
            return target;
        }
    }

    /// <summary>Prüft atomar im Host-Registrierungsabschnitt, ob ein Host erzeugt werden darf.
    /// Während eines Übergangs wird die Projekt-ID stattdessen gemerkt; quarantänierte Projekte
    /// werden niemals erneut gestartet und auch nicht zusätzlich als normaler Ingest behandelt.</summary>
    internal bool MayCreateHost(Guid projectId, bool allowDuringPluginSwitch)
    {
        lock (_sync)
        {
            if (_quarantinedHosts.ContainsKey(projectId))
                return false;
            if (!allowDuringPluginSwitch && _state != OrchestrationPluginSwitchState.Stable)
            {
                _suppressedIngestProjectIds.Add(projectId);
                return false;
            }

            return true;
        }
    }

    internal bool IsQuarantined(Guid projectId)
    {
        lock (_sync) return _quarantinedHosts.ContainsKey(projectId);
    }

    internal IReadOnlyList<Guid> GetSuppressedIngestProjectIds()
    {
        lock (_sync) return _suppressedIngestProjectIds.OrderBy(x => x).ToArray();
    }

    internal IReadOnlyList<(Guid ProjectId, string Outcome)> GetTerminatedSwitchProjects()
    {
        lock (_sync) return _terminatedSwitchProjects.ToArray();
    }

    internal IReadOnlyList<ProjectOrchestrationQuarantineSnapshot> GetQuarantinedProjects()
    {
        lock (_sync)
        {
            return _quarantinedHosts.Values
                .Select(x => new ProjectOrchestrationQuarantineSnapshot(x.ProjectId, x.Outcome, x.SinceUtc))
                .OrderBy(x => x.ProjectId)
                .ToArray();
        }
    }

    internal ProjectOrchestrationQuarantineSnapshot? GetQuarantine(Guid projectId)
    {
        lock (_sync)
        {
            return _quarantinedHosts.TryGetValue(projectId, out var entry)
                ? new ProjectOrchestrationQuarantineSnapshot(projectId, entry.Outcome, entry.SinceUtc)
                : null;
        }
    }

    internal void RecordTerminationOutcomes(IEnumerable<(Guid ProjectId, string Outcome)> outcomes)
    {
        lock (_sync)
        {
            _terminatedSwitchProjects.AddRange(outcomes);
        }
    }

    internal void Quarantine(Guid projectId, ProjectOrchestrationHostEntry entry, string outcome)
    {
        lock (_sync)
        {
            if (!_quarantinedHosts.ContainsKey(projectId))
                _quarantinedHosts[projectId] = new ProjectOrchestrationQuarantinedHost(projectId, entry, outcome, DateTimeOffset.UtcNow);
        }
    }

    internal HashSet<Guid> GetUnprovenTerminationProjectIds()
    {
        lock (_sync)
        {
            return _terminatedSwitchProjects
                .Where(x => x.Outcome is not ("controlled" or "timeout-kill"))
                .Select(x => x.ProjectId)
                .ToHashSet();
        }
    }

    internal IReadOnlyList<Guid> TakeSuppressedForResume(IReadOnlySet<Guid> excludedProjectIds)
    {
        lock (_sync)
        {
            return _suppressedIngestProjectIds
                .Where(x => !excludedProjectIds.Contains(x))
                .ToArray();
        }
    }

    internal void ClearSuppressed()
    {
        lock (_sync)
        {
            _suppressedIngestProjectIds.Clear();
        }
    }

    /// <summary>Gibt Quarantänen frei, deren Host-Schleife inzwischen nachweislich beendet ist
    /// und deren Teardown-Nachweis vollständig vorliegt. Die Rückgabe dient ausschließlich der
    /// Diagnose; die fachliche Wiederanstoßentscheidung bleibt beim Manager.</summary>
    internal IReadOnlyList<ProjectOrchestrationQuarantineSnapshot> ReleaseProvenTerminations()
    {
        lock (_sync)
        {
            var released = new List<ProjectOrchestrationQuarantineSnapshot>();
            foreach (var (projectId, quarantined) in _quarantinedHosts.ToArray())
            {
                if (!quarantined.Entry.RunTask.IsCompleted
                    || quarantined.Entry.Host.PluginSwitchTeardownEvidence?.IsReliable != true)
                {
                    continue;
                }

                _quarantinedHosts.Remove(projectId);
                released.Add(new ProjectOrchestrationQuarantineSnapshot(projectId, quarantined.Outcome, quarantined.SinceUtc));
            }

            return released;
        }
    }

    internal bool HasQuarantinedProjects
    {
        get { lock (_sync) return _quarantinedHosts.Count > 0; }
    }

    /// <summary>Momentaufnahme aller quarantänierten Einträge samt ihres Retry-Zustands für den
    /// begrenzten Backoff-Nachweis des Reapers. Die zurückgegebenen Objekte sind die verwalteten
    /// Instanzen selbst: Der Reaper aktualisiert ihren Retry-Zähler und ihr nächstes Retry-Datum
    /// jeweils unter <see cref="Sync"/>.</summary>
    internal IReadOnlyList<ProjectOrchestrationQuarantinedHost> GetQuarantinedEntries()
    {
        lock (_sync) return _quarantinedHosts.Values.ToArray();
    }

    /// <summary>Verbucht eine ausgeführte Nachweis-Wiederholung eines quarantänierten Hosts mit
    /// exponentiellem Backoff (1 s, 2 s, 4 s …, gedeckelt bei 60 s): Die Wiederholungen bleiben
    /// damit begrenzt und schonend, statt den transienten Fehlerpfad im engen Reaper-Takt zu
    /// hämmern; der nachträgliche Nachweis bleibt für späte, aber echte Enden offen.</summary>
    internal void RecordEvidenceRetry(Guid projectId)
    {
        lock (_sync)
        {
            if (!_quarantinedHosts.TryGetValue(projectId, out var quarantined))
                return;
            quarantined.EvidenceRetryCount++;
            var delaySeconds = Math.Min(Math.Pow(2, Math.Min(quarantined.EvidenceRetryCount, 6)), 60);
            quarantined.NextEvidenceRetryUtc = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(delaySeconds);
        }
    }

    /// <summary>Entfernt alle quarantänierten Host-Einträge für die finale Manager-Entsorgung.
    /// Danach besitzt die Zustandsmaschine keinen weiteren Verweis mehr auf sie.</summary>
    internal IReadOnlyList<ProjectOrchestrationHostEntry> DrainQuarantinedEntries()
    {
        lock (_sync)
        {
            var entries = _quarantinedHosts.Values.Select(x => x.Entry).ToArray();
            _quarantinedHosts.Clear();
            return entries;
        }
    }
}
