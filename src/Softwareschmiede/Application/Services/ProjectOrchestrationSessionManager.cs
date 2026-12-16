using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Zustand der Pluginwechsel-Zustandsmaschine (Variante B) des Orchestrierungs-Managers.</summary>
public enum OrchestrationPluginSwitchState
{
    /// <summary>Kein Übergang aktiv; die wirksame Auswahl ist stabil.</summary>
    Stable,

    /// <summary>Der Wechsel wurde angefordert; neue Starts sind zentral gesperrt.</summary>
    SwitchRequested,

    /// <summary>Die alten Sessions werden kontrolliert beendet.</summary>
    TerminatingOldSessions,

    /// <summary>Die Zielauswahl wird atomar geschrieben.</summary>
    CommitSelection,

    /// <summary>Die betroffenen Projekte werden deterministisch wieder angestoßen.</summary>
    RebuildPending,
}

/// <summary>Ergebnis der Beendigungsphase eines Pluginwechsels.</summary>
/// <param name="Success">Ob alle betroffenen Hosts nachweisbar beendet wurden.</param>
/// <param name="FailureReasons">Verständliche geheimnisfreie Fehlschlaggründe.</param>
public sealed record OrchestrationPluginSwitchBeginResult(bool Success, IReadOnlyList<string> FailureReasons)
{
    /// <summary>Erfolgreiche Beendigungsphase.</summary>
    public static OrchestrationPluginSwitchBeginResult Completed { get; } = new(true, []);
}

/// <summary>Verwaltet genau eine langlebige Orchestrierungs-Session je Projekt. Der Manager
/// startet Hosts bei eingehenden smarten Ereignissen sowie nach einem Anwendungsneustart für
/// alle Projekte mit persistierter SessionId oder vorgehaltenen Ereignissen und stellt sicher,
/// dass niemals Parallelsessions desselben Projekts entstehen. Der gesamte Pfad ist ausschließlich
/// über den internen, nicht UI-exponierten Aktivierungsschalter erreichbar (der öffentliche
/// Modus-Schalter folgt in Schritt 7); ohne Aktivierung bleibt der klassische Modus unverändert.</summary>
public sealed class ProjectOrchestrationSessionManager : IAsyncDisposable, IDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOrchestrationMcpServer _mcpServer;
    private readonly IOrchestrationAgentBackendFactory _backendFactory;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ProjectOrchestrationSessionManager> _logger;
    private static readonly TimeSpan DefaultHostSwitchTerminationTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultPluginSwitchTotalBudget = TimeSpan.FromSeconds(90);

    private readonly string _sessionRootBase;
    private readonly TimeSpan? _hostIdleWaitInterval;
    private readonly TimeSpan _hostSwitchTerminationTimeout;
    private readonly TimeSpan _pluginSwitchTotalBudget;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, HostEntry> _hosts = [];
    private readonly HashSet<Guid> _suppressedIngestProjectIds = [];
    private readonly List<(Guid ProjectId, string Outcome)> _terminatedSwitchProjects = [];
    private OrchestrationPluginSwitchState _switchState = OrchestrationPluginSwitchState.Stable;
    private string? _switchTargetPluginId;
    private CancellationTokenSource? _run;
    private bool _disposed;

    private sealed class HostEntry(ProjectOrchestrationSessionHost host, Task runTask)
    {
        public ProjectOrchestrationSessionHost Host { get; } = host;
        public Task RunTask { get; } = runTask;
    }

    /// <summary>Erstellt den Manager.</summary>
    /// <param name="scopeFactory">Scope-Fabrik für die scoped Persistenzdienste.</param>
    /// <param name="mcpServer">Der interne MCP-Server (Token-Erzeugung/-Widerruf, Batch-Korrelation).</param>
    /// <param name="backendFactory">Die auswahlauflösende Orchestrierungs-Agenten-Backend-Factory (produktiv Copilot/Devin benannt, in Tests gefälscht/aufzeichnend). Sie wird je Sessionstart befragt, damit Auswahländerungen ohne Anwendungsneustart wirken.</param>
    /// <param name="loggerFactory">Loggerfabrik für die Hosts.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="sessionRootBase">Wurzelverzeichnis der geschützten Sessionverzeichnisse;
    /// <see langword="null"/> nutzt den Standardpfad im lokalen Anwendungsdatenverzeichnis.</param>
    /// <param name="hostIdleWaitInterval">Warteintervall bei inaktiven Session-Hosts;
    /// <see langword="null"/> nutzt den produktiven Standardwert.</param>
    /// <param name="hostSwitchTerminationTimeout">Kontrolliertes Beendigungsbudget je Host beim
    /// Pluginwechsel; <see langword="null"/> nutzt die produktiven 20 Sekunden.</param>
    /// <param name="pluginSwitchTotalBudget">Hartes Gesamtbudget aller parallelen Host-Beendigungen
    /// beim Pluginwechsel; <see langword="null"/> nutzt die produktiven 90 Sekunden.</param>
    public ProjectOrchestrationSessionManager(
        IServiceScopeFactory scopeFactory,
        IOrchestrationMcpServer mcpServer,
        IOrchestrationAgentBackendFactory backendFactory,
        ILoggerFactory loggerFactory,
        ILogger<ProjectOrchestrationSessionManager> logger,
        string? sessionRootBase = null,
        TimeSpan? hostIdleWaitInterval = null,
        TimeSpan? hostSwitchTerminationTimeout = null,
        TimeSpan? pluginSwitchTotalBudget = null)
    {
        _scopeFactory = scopeFactory;
        _mcpServer = mcpServer;
        _backendFactory = backendFactory;
        _loggerFactory = loggerFactory;
        _logger = logger;
        _hostIdleWaitInterval = hostIdleWaitInterval;
        _hostSwitchTerminationTimeout = hostSwitchTerminationTimeout ?? DefaultHostSwitchTerminationTimeout;
        _pluginSwitchTotalBudget = pluginSwitchTotalBudget ?? DefaultPluginSwitchTotalBudget;
        _sessionRootBase = sessionRootBase ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Softwareschmiede", "orchestration-sessions");
    }

    /// <summary>Die Anzahl aktuell laufender Hosts (diagnostisch/testbar).</summary>
    public int ActiveHostCount
    {
        get { lock (_sync) return _hosts.Count; }
    }

    /// <summary>Der aktuelle Zustand der Pluginwechsel-Zustandsmaschine (diagnostisch/testbar).</summary>
    public OrchestrationPluginSwitchState SwitchState
    {
        get { lock (_sync) return _switchState; }
    }

    /// <summary>Ob aktuell ein Pluginwechsel läuft und neue Hoststarts zentral gesperrt sind.</summary>
    public bool IsPluginSwitchInProgress
    {
        get { lock (_sync) return _switchState != OrchestrationPluginSwitchState.Stable; }
    }

    /// <summary>Momentaufnahme der Merkliste während des Wechsels unterdrückter Projekt-Benachrichtigungen (diagnostisch/testbar).</summary>
    public IReadOnlyList<Guid> GetSuppressedIngestProjectIds()
    {
        lock (_sync) return _suppressedIngestProjectIds.OrderBy(x => x).ToArray();
    }

    /// <summary>Momentaufnahme der Abschlussliste der durch den Wechsel beendeten Projekte mit ihrem Beendigungsausgang (diagnostisch/testbar).</summary>
    public IReadOnlyList<(Guid ProjectId, string Outcome)> GetTerminatedSwitchProjects()
    {
        lock (_sync) return _terminatedSwitchProjects.ToArray();
    }

    /// <summary>Liefert die aktuelle ACP-SessionId des Projekt-Hosts (diagnostisch/testbar).</summary>
    public string? GetSessionId(Guid projectId)
    {
        lock (_sync)
        {
            return _hosts.TryGetValue(projectId, out var entry) ? entry.Host.CurrentSessionId : null;
        }
    }

    /// <summary>Liefert einen Momentaufnahme der flüchtigen Host-Laufzeit für die Projekt-UI;
    /// <see langword="null"/>, wenn aktuell kein laufender Host existiert. Die durable SessionId
    /// und der Pausezustand bleiben weiterhin persistierte Datenbankfakten.</summary>
    public ProjectOrchestrationHostRuntimeSnapshot? GetRuntimeSnapshot(Guid projectId)
    {
        lock (_sync)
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

    /// <summary>Prüft, ob der produktive globale Verarbeitungsmodus die smarte Orchestrierung aktiviert.</summary>
    public async Task<bool> IsEnabledAsync(CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        return await settings.GetScmProcessingModeAsync(ct).ConfigureAwait(false) == ScmProcessingMode.SmartOrchestration;
    }

    /// <summary>Meldet die durable Aufnahme eines smarten Ereignisses: stellt sicher, dass genau
    /// ein Host für das Projekt existiert, und weckt dessen Zustellschleife.</summary>
    public async Task NotifyEventIngestedAsync(Guid projectId, CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var completing = await db.Projects.AsNoTracking()
                .Where(x => x.Id == projectId)
                .Select(x => x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (completing)
            {
                // Eine alte Session im kontrollierten Abschluss wird nicht wiederbelebt. Das neue
                // Ereignis bleibt durable vorgehalten; erst eine spätere neue Session darf es nach
                // abgeschlossenem Übergang verarbeiten.
                _logger.LogInformation("Ein smartes Ereignis für Projekt {ProjektId} wird nicht zugestellt, weil dort der kontrollierte Abschluss läuft.", projectId);
                return;
            }
        }

        if (TrySuppressDuringPluginSwitch(projectId, "Ereignis"))
            return;

        var host = EnsureHost(projectId);
        host.NotifyEventsAvailable();
    }

    /// <summary>Meldet die durable Aufnahme eines Benutzer-Zwischenprompts: stellt genau einen
    /// Host sicher und weckt dessen streng sequenzierte Zustellschleife. Eine Session im
    /// kontrollierten Abschluss wird nicht wiederbelebt; der fachliche Enqueue-Dienst lehnt
    /// diesen Fall bereits ab.</summary>
    public async Task NotifyUserPromptEnqueuedAsync(Guid projectId, CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
            throw new InvalidOperationException("Zwischenprompts sind nur im aktiven smarten Orchestrierungsmodus zulässig.");

        if (TrySuppressDuringPluginSwitch(projectId, "Zwischenprompt"))
            return;

        var host = EnsureHost(projectId);
        host.NotifyEventsAvailable();
    }

    /// <summary>Trägt eine Benachrichtigung während des Pluginwechsels in die Merkliste
    /// unterdrückter Projekte ein statt einen Host zu erzeugen oder zu wecken. Die durable
    /// Arbeit selbst bleibt unverändert im Store; die Merkliste wird beim deterministischen
    /// Wiederanstoß nach dem Commit bzw. beim Fehlschlag-Rollback unter alter Auswahl erneut
    /// angestoßen und kann so niemals verloren gehen.</summary>
    /// <returns><see langword="true"/>, wenn die Benachrichtigung unterdrückt wurde.</returns>
    private bool TrySuppressDuringPluginSwitch(Guid projectId, string kind)
    {
        lock (_sync)
        {
            if (_switchState == OrchestrationPluginSwitchState.Stable)
                return false;
            _suppressedIngestProjectIds.Add(projectId);
        }

        _logger.LogInformation("Die {Art}-Benachrichtigung für Projekt {ProjektId} wird während des Pluginwechsels unterdrückt und in der Merkliste vorgehalten.", kind, projectId);
        return true;
    }

    /// <summary>Weckt einen bereits vorhandenen Host nach projektbezogenen Steueränderungen
    /// (insbesondere Pausenende). Es wird bewusst kein neuer Host erzeugt: Ohne durable Arbeit
    /// oder bestehende Session darf eine reine Steueränderung keine Orchestrierung starten.</summary>
    public void NotifyExistingHost(Guid projectId)
    {
        lock (_sync)
        {
            if (_hosts.TryGetValue(projectId, out var entry) && !entry.RunTask.IsCompleted)
                entry.Host.NotifyEventsAvailable();
        }
    }

    /// <summary>Leitet den kontrollierten Abschluss aller aktiven oder ereignisbelegten
    /// Orchestrierungs-Sessions ein. Bereits zugestellte Verarbeitung läuft zu Ende; neue
    /// Ereignisse werden nicht mehr zugestellt. Der Aufruf blockiert nicht auf den Turn-Abschluss.</summary>
    /// <returns>Die Anzahl markierter Projekte.</returns>
    public async Task<int> BeginControlledCompletionAsync(CancellationToken ct = default)
    {
        List<Guid> projectIds;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var withSessions = await db.Projects
                .Where(x => x.OrchestrationSessionId != null)
                .Select(x => x.Id)
                .ToListAsync(ct).ConfigureAwait(false);
            var withEvents = await db.ProjectOrchestrationEvents
                .Where(x => x.Status == ProjectOrchestrationEventStatus.Pending
                            || x.Status == ProjectOrchestrationEventStatus.Delivered
                            || x.Status == ProjectOrchestrationEventStatus.Processing)
                .Select(x => x.ProjectId)
                .Distinct()
                .ToListAsync(ct).ConfigureAwait(false);
            projectIds = withSessions.Union(withEvents).Distinct().ToList();
            if (projectIds.Count == 0)
                return 0;

            var projects = await db.Projects
                .Where(x => projectIds.Contains(x.Id))
                .ToListAsync(ct).ConfigureAwait(false);
            foreach (var project in projects)
                project.OrchestrationTransitionState = ProjectOrchestrationTransitionState.Completing;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            projectIds = projects.Select(x => x.Id).ToList();
        }

        foreach (var projectId in projectIds)
        {
            var host = EnsureHost(projectId);
            host.BeginControlledCompletion();
        }

        _logger.LogInformation("Der kontrollierte Orchestrierungsabschluss wurde für {Anzahl} Projekte eingeleitet.", projectIds.Count);
        return projectIds.Count;
    }

    /// <summary>Startet den serialisierten Pluginwechsel (Variante B): sperrt neue Hoststarts
    /// zentral, ermittelt alle Hosts, deren gebundene/aktive Plugin-ID nicht der Zielauswahl
    /// entspricht oder die keine gebundene ID besitzen, entfernt sie aus der Host-Tabelle und
    /// beendet sie parallel kontrolliert (je Host 20 s, danach erzwungener Prozessbaum-Kill;
    /// hartes Gesamtbudget 90 s). Jedes beendete Projekt wird mit seinem Beendigungsausgang in
    /// die Abschlussliste <c>TerminatedSwitchProjectIds</c> eingetragen und geheimnisfrei
    /// protokolliert. Bei verbleibender nachweisbarer Aktivität schlägt der Übergang fehl: Die
    /// Auswahl bleibt unverändert und der aktive zweistufige Rollback-Wiederanstoß unter der
    /// alten Auswahl wird sofort ausgeführt, bevor diese Methode mit dem Fehlschlag zurückkehrt.
    /// Bei Erfolg verbleibt die Zustandsmaschine in der Beendigungsphase, bis
    /// <see cref="CommitPluginSwitchAsync"/> nach dem atomaren Schreiben der Zielauswahl die
    /// deterministische Wiederaufnahme auslöst.</summary>
    public async Task<OrchestrationPluginSwitchBeginResult> BeginPluginSwitchAsync(string targetPluginId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(targetPluginId))
            throw new ArgumentException("Die Ziel-Plugin-ID des Wechsels darf nicht leer sein.", nameof(targetPluginId));
        targetPluginId = targetPluginId.Trim();

        List<KeyValuePair<Guid, HostEntry>> affected;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_switchState != OrchestrationPluginSwitchState.Stable)
                throw new InvalidOperationException("Es läuft bereits ein Pluginwechsel; parallele Übergänge sind ausgeschlossen.");
            _switchState = OrchestrationPluginSwitchState.SwitchRequested;
            _switchTargetPluginId = targetPluginId;
            _suppressedIngestProjectIds.Clear();
            _terminatedSwitchProjects.Clear();
            _switchState = OrchestrationPluginSwitchState.TerminatingOldSessions;
            affected = _hosts
                .Where(pair => !pair.Value.RunTask.IsCompleted && !HostMatchesTargetPlugin(pair.Value.Host, targetPluginId))
                .ToList();
            foreach (var pair in affected)
                _hosts.Remove(pair.Key);
        }

        _logger.LogInformation("Pluginwechsel auf '{ZielPlugin}' eingeleitet; {Anzahl} bestehende Hosts werden kontrolliert beendet.", targetPluginId, affected.Count);
        if (affected.Count == 0)
        {
            return OrchestrationPluginSwitchBeginResult.Completed;
        }

        using var budgetCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budgetCancellation.CancelAfter(_pluginSwitchTotalBudget);
        var terminations = affected
            .Select(pair => TerminateHostForPluginSwitchAsync(pair.Key, pair.Value, budgetCancellation.Token))
            .ToArray();
        try
        {
            await Task.WhenAll(terminations).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Einzelne Fehlschläge werden je Host als Ausgang erfasst; WhenAll wirft hier nur,
            // weil das Gesamtbudget bzw. das Aufrufertoken ausgelöst hat — die Auswertung erfolgt
            // unten einzeln je Beendigungsaufgabe.
        }

        var outcomes = new List<(Guid ProjectId, string Outcome)>();
        for (var index = 0; index < terminations.Length; index++)
        {
            var projectId = affected[index].Key;
            var task = terminations[index];
            if (task.IsCompletedSuccessfully)
            {
                outcomes.Add((projectId, task.Result));
            }
            else if (task.IsCompleted)
            {
                outcomes.Add((projectId, "error:" + (task.Exception?.InnerException?.GetType().Name ?? "unbekannt")));
            }
            else
            {
                outcomes.Add((projectId, "timeout-unresolved"));
            }
        }

        lock (_sync)
        {
            _terminatedSwitchProjects.AddRange(outcomes);
        }

        foreach (var outcome in outcomes.OrderBy(x => x.ProjectId))
        {
            _logger.LogInformation("Pluginwechsel-Beendigung: Projekt {ProjektId} → {Ausgang}.", outcome.ProjectId, outcome.Outcome);
        }

        var unresolved = outcomes.Where(x => x.Outcome == "timeout-unresolved").Select(x => x.ProjectId).ToArray();
        if (unresolved.Length > 0)
        {
            _logger.LogWarning("Der Pluginwechsel auf '{ZielPlugin}' schlägt fehl: {Anzahl} Hosts konnten innerhalb des Budgets nicht nachweisbar beendet werden; die bisherige Auswahl bleibt wirksam und die beendeten Projekte werden unter ihr wieder angestoßen.", targetPluginId, unresolved.Length);
            await RollbackPluginSwitchAsync(CancellationToken.None).ConfigureAwait(false);
            return new OrchestrationPluginSwitchBeginResult(false,
            [
                "Der Pluginwechsel konnte nicht abgeschlossen werden: Mindestens eine bestehende Orchestrierungs-Session konnte innerhalb des Zeitbudgets nicht nachweisbar beendet werden. Die bisherige Plugin-Auswahl bleibt unverändert wirksam; beendete Sessions werden unter ihr wieder angestoßen.",
            ]);
        }

        return OrchestrationPluginSwitchBeginResult.Completed;
    }

    /// <summary>Schließt den Pluginwechsel nach dem atomaren Schreiben der Zielauswahl ab:
    /// zweistufiger deterministischer Wiederanstoß (Merkliste unterdrückter Benachrichtigungen,
    /// danach vollständiger idempotenter pending-Rescan) unter der nun wirksamen Zielauswahl.
    /// Erst nach Abschluss beider Stufen wird die Sperrung aufgehoben und der Übergang ist wieder
    /// stabil. Neue Hosts entstehen dabei ausschließlich mit dem Ziel-Backend; wegen der
    /// Plugin-Bindung wird niemals eine pluginfremde Session geladen.</summary>
    public async Task CommitPluginSwitchAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            if (_switchState == OrchestrationPluginSwitchState.Stable)
                throw new InvalidOperationException("Es liegt kein aktiver Pluginwechsel vor, der abgeschlossen werden könnte.");
            _switchState = OrchestrationPluginSwitchState.CommitSelection;
        }

        await ResumeAfterPluginSwitchAsync(ct).ConfigureAwait(false);
        string? target;
        lock (_sync)
        {
            target = _switchTargetPluginId;
            _switchState = OrchestrationPluginSwitchState.Stable;
            _switchTargetPluginId = null;
        }

        _logger.LogInformation("Der Pluginwechsel auf '{ZielPlugin}' wurde abgeschlossen; betroffene Projekte wurden unter der Zielauswahl wieder angestoßen.", target);
    }

    /// <summary>Führt den aktiven Fehlschlag-Rollback des Pluginwechsels aus: denselben
    /// zweistufigen Wiederaufnahmeweg (Merkliste + vollständiger idempotenter pending-Rescan)
    /// unter der unveränderten bisherigen Plugin-Auswahl, ohne dass ein App-Neustart oder ein
    /// neues Ereignis erforderlich wäre. Die Sperrung neuer Starts bleibt bis zum Abschluss des
    /// Wiederanstoßes wirksam; erst danach ist der Übergang wieder stabil unter alter Auswahl.</summary>
    public async Task RollbackPluginSwitchAsync(CancellationToken ct = default)
    {
        lock (_sync)
        {
            if (_switchState == OrchestrationPluginSwitchState.Stable)
                return;
        }

        await ResumeAfterPluginSwitchAsync(ct).ConfigureAwait(false);
        lock (_sync)
        {
            _switchState = OrchestrationPluginSwitchState.Stable;
            _switchTargetPluginId = null;
        }

        _logger.LogInformation("Der Fehlschlag-Rollback des Pluginwechsels wurde abgeschlossen; betroffene Projekte wurden unter der unveränderten bisherigen Auswahl wieder angestoßen.");
    }

    /// <summary>Der gemeinsame zweistufige Wiederanstoß nach Commit und Fehlschlag-Rollback:
    /// Stufe a stößt jede Merklisten-Projekt-ID erneut über den normalen Ingest-Pfad an und leert
    /// die Merkliste; Stufe b führt den vollständigen idempotenten pending-Rescan als
    /// Sicherheitsnetz-Invariante aus. Die Sperrung bleibt während beider Stufen wirksam, sodass
    /// zu keinem Zeitpunkt Parallelität desselben Projekts oder beider Plugins entsteht.</summary>
    private async Task ResumeAfterPluginSwitchAsync(CancellationToken ct)
    {
        List<Guid> suppressed;
        lock (_sync)
        {
            _switchState = OrchestrationPluginSwitchState.RebuildPending;
            suppressed = _suppressedIngestProjectIds.ToList();
        }

        foreach (var projectId in suppressed)
        {
            try
            {
                await ResumeProjectIngestAsync(projectId, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Verbleibende Host-Neustartfehler einzelner Projekte sind projektbezogene
                // sichtbare Runtime-Fehler; der durable pending-Stand bleibt erhalten und wird
                // über den normalen Wiederholungs-/Recoverypfad weiter angestoßen.
                _logger.LogError(ex, "Der Wiederanstoß des unterdrückten Projekts {ProjektId} nach dem Pluginwechsel ist fehlgeschlagen; der durable Stand bleibt erhalten.", projectId);
            }
        }

        lock (_sync)
        {
            _suppressedIngestProjectIds.Clear();
        }

        await RunPendingWorkRescanAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Der normale Ingest-Wiederanstoß eines einzelnen Projekts ohne Unterdrückungslogik:
    /// wie bei einer frischen Ereignis-Benachrichtigung wird — sofern kein kontrollierter
    /// Abschluss läuft — genau ein Host sichergestellt und geweckt. Der Pfad ist idempotent,
    /// weil die Zustellung dedupliziert und bereits zugestellte Batches nicht erneut öffnet.</summary>
    private async Task ResumeProjectIngestAsync(Guid projectId, CancellationToken ct)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
            return;

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var completing = await db.Projects.AsNoTracking()
                .Where(x => x.Id == projectId)
                .Select(x => x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (completing)
                return;
        }

        var host = EnsureHost(projectId);
        host.NotifyEventsAvailable();
    }

    /// <summary>Vollständiger idempotenter pending-Rescan aller Projekte: Jedes Projekt mit
    /// durablem pending Stand (nicht quittierte/pending SCM-Ereignisse oder nicht zugestellte
    /// Benutzer-Zwischenprompts) wird über den normalen Ingest-Pfad re-notifiziert. Der Rescan
    /// ist die Sicherheitsnetz-Invariante nach dem Pluginwechsel-Commit, im Fehlschlag-Rollback
    /// und einmalig nach der Session-Wiederherstellung: Auch ein im Übergangs- oder
    /// Neustartfenster eingegangenes Ereignis eines Projekts ohne Host wird spätestens hier
    /// wieder angestoßen — ohne App-Neustart und ohne neues Ereignis.</summary>
    /// <returns>Die Anzahl re-notifizierter Projekte.</returns>
    public async Task<int> RunPendingWorkRescanAsync(CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
            return 0;

        List<Guid> projectIds;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var withEvents = await db.ProjectOrchestrationEvents.AsNoTracking()
                .Where(x => x.Status == ProjectOrchestrationEventStatus.Pending
                            || x.Status == ProjectOrchestrationEventStatus.Delivered
                            || x.Status == ProjectOrchestrationEventStatus.Processing)
                .Select(x => x.ProjectId)
                .Distinct()
                .ToListAsync(ct).ConfigureAwait(false);
            var withUserPrompts = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                .Where(x => x.Status == ProjectOrchestrationUserPromptStatus.Pending
                            || x.Status == ProjectOrchestrationUserPromptStatus.Processing)
                .Select(x => x.ProjectId)
                .Distinct()
                .ToListAsync(ct).ConfigureAwait(false);
            projectIds = withEvents.Union(withUserPrompts).Distinct().ToList();
        }

        var resumed = 0;
        foreach (var projectId in projectIds)
        {
            try
            {
                await ResumeProjectIngestAsync(projectId, ct).ConfigureAwait(false);
                resumed++;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Der pending-Rescan-Wiederanstoß für Projekt {ProjektId} ist fehlgeschlagen; der durable Stand bleibt erhalten.", projectId);
            }
        }

        if (projectIds.Count > 0)
            _logger.LogInformation("Der idempotente pending-Rescan hat {Anzahl} Projekte mit durablem pending Stand erneut angestoßen.", resumed);
        return resumed;
    }

    private static bool HostMatchesTargetPlugin(ProjectOrchestrationSessionHost host, string targetPluginId)
    {
        var active = host.ActivePluginId;
        var bound = host.BoundSessionPluginId;
        if (active is null && string.IsNullOrWhiteSpace(bound))
        {
            // Keine gebundene ID: Der Host wird per Vertrag beendet, auch wenn er noch keinen
            // Agentenprozess besitzt — die Beendigung ist dann trivial, aber die Host-Tabelle
            // bleibt für die Zielauswahl sauber.
            return false;
        }

        var effective = active ?? OrchestrationPluginDisplayNames.NormalizeBinding(bound, AppSettingService.DefaultOrchestrationPluginId);
        return string.Equals(effective, targetPluginId, StringComparison.Ordinal);
    }

    /// <summary>Beendet einen einzelnen Host für den Pluginwechsel mit hostbezogenem Budget:
    /// zunächst kontrolliert, nach Ablauf erzwungen über Prozessende (Dispose) mit kurzer
    /// Nachfrist. Der Rückgabewert ist der geheimnisfreie Beendigungsausgang für die
    /// Abschlussliste: <c>controlled</c>, <c>timeout-kill</c>, <c>timeout-unresolved</c> oder
    /// <c>error:&lt;Typ&gt;</c>.</summary>
    private async Task<string> TerminateHostForPluginSwitchAsync(Guid projectId, HostEntry entry, CancellationToken ct)
    {
        var host = entry.Host;
        try
        {
            var termination = host.TerminateForPluginSwitchAsync(CancellationToken.None);
            var controlled = await Task.WhenAny(termination, Task.Delay(_hostSwitchTerminationTimeout, ct)).ConfigureAwait(false);
            if (controlled == termination)
            {
                await termination.ConfigureAwait(false);
                return "controlled";
            }

            // Erzwungene Beendigung nach dem hostbezogenen Budget: Prozessbaumende über die
            // Entsorgung (Tokenwiderruf inklusive) und kurze Nachfrist auf das Schleifenende.
            try { await host.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { }
            var grace = await Task.WhenAny(entry.RunTask, Task.Delay(TimeSpan.FromSeconds(5), ct)).ConfigureAwait(false);
            return grace == entry.RunTask ? "timeout-kill" : "timeout-unresolved";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Gesamtbudget oder Aufruferabbruch: Die kontrollierte Wartezeit ist erschöpft; die
            // erzwungene Beendigung wird noch versucht, der Host gilt aber als nicht nachweisbar
            // kontrolliert beendet.
            try { await host.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { }
            return "timeout-unresolved";
        }
        catch (Exception ex)
        {
            return "error:" + ex.GetType().Name;
        }
    }

    /// <summary>Stellt nach einem Anwendungsneustart die zuvor aktiven Sessions wieder her:
    /// Alle Projekte mit persistierter SessionId oder vorgehaltenen/nicht abgeschlossenen
    /// Ereignissen erhalten einen Host, der die vorherige Session lädt und den Neustart als
    /// Initialprompt mit der Aufforderung zur Fortsetzung erhält. Unverarbeitete Ereignisse
    /// bleiben durable erhalten; nicht abgeschlossene Zustellungen werden im Host wieder
    /// vorgehalten statt verloren zu gehen.</summary>
    public async Task RestoreSessionsAsync(CancellationToken ct = default)
    {
        var smartEnabled = await IsEnabledAsync(ct).ConfigureAwait(false);
        List<Guid> projectIds;
        HashSet<Guid> completingProjectIds;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            completingProjectIds = (await db.Projects.AsNoTracking()
                .Where(x => x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
                .Select(x => x.Id)
                .ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
            projectIds = completingProjectIds.ToList();
            if (smartEnabled)
            {
                var withSessions = await db.Projects.AsNoTracking()
                    .Where(x => x.OrchestrationSessionId != null)
                    .Select(x => x.Id)
                    .ToListAsync(ct).ConfigureAwait(false);
                var withEvents = await db.ProjectOrchestrationEvents.AsNoTracking()
                    .Where(x => x.Status == ProjectOrchestrationEventStatus.Pending
                                || x.Status == ProjectOrchestrationEventStatus.Delivered
                                || x.Status == ProjectOrchestrationEventStatus.Processing)
                    .Select(x => x.ProjectId)
                    .Distinct()
                    .ToListAsync(ct).ConfigureAwait(false);
                var withUserPrompts = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .Where(x => x.Status == ProjectOrchestrationUserPromptStatus.Pending
                                || x.Status == ProjectOrchestrationUserPromptStatus.Processing)
                    .Select(x => x.ProjectId)
                    .Distinct()
                    .ToListAsync(ct).ConfigureAwait(false);
                projectIds = projectIds.Union(withSessions).Union(withEvents).Union(withUserPrompts).Distinct().ToList();
            }
        }

        if (projectIds.Count == 0)
        {
            _logger.LogDebug("Keine Orchestrierungs-Sessions zur Wiederherstellung vorhanden (smarter Modus: {SmartAktiv}).", smartEnabled);
            return;
        }

        foreach (var projectId in projectIds)
        {
            var host = EnsureHost(projectId);
            if (completingProjectIds.Contains(projectId))
                host.BeginControlledCompletion();
            else
                host.NotifyEventsAvailable();
        }

        _logger.LogInformation("{Anzahl} Orchestrierungs-Sessions werden nach dem Anwendungsneustart wiederhergestellt (davon {AbschlussAnzahl} im kontrollierten Abschluss).",
            projectIds.Count, completingProjectIds.Count);

        // Sicherheitsnetz-Invariante nach dem Neustart: einmalig derselbe idempotente
        // pending-Rescan wie nach dem Pluginwechsel-Commit. Ein im Übergangs- oder
        // Neustartfenster eingegangenes Ereignis eines Projekts ohne wiederhergestellten Host
        // (dessen Ingest-Benachrichtigung die flüchtige Merkliste nie erreicht hat) wird damit
        // spätestens beim nächsten Anwendungsstart angestoßen.
        if (smartEnabled)
        {
            await RunPendingWorkRescanAsync(ct).ConfigureAwait(false);
        }
    }

    private ProjectOrchestrationSessionHost EnsureHost(Guid projectId)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_hosts.TryGetValue(projectId, out var existing) && !existing.RunTask.IsCompleted)
            {
                return existing.Host;
            }

            // Genau ein Host je Projekt: Der Serialisierungspunkt ist diese Sperre; ein
            // verwaister Eintrag (abgeschlossene Schleife) wird ersetzt statt verdoppelt.
            existing?.Host.DisposeAsync().AsTask().GetAwaiter().GetResult();
            _run ??= new CancellationTokenSource();
            var sessionRoot = Path.Combine(_sessionRootBase, projectId.ToString("N"));
            var host = new ProjectOrchestrationSessionHost(
                projectId,
                _scopeFactory,
                _backendFactory,
                _mcpServer,
                sessionRoot,
                _loggerFactory.CreateLogger<ProjectOrchestrationSessionHost>(),
                _hostIdleWaitInterval);
            var runTask = Task.Run(() => host.RunAsync(_run.Token));
            _hosts[projectId] = new HostEntry(host, runTask);
            _logger.LogInformation("Orchestrierungs-Host für Projekt {ProjektId} gestartet.", projectId);
            return host;
        }
    }

    /// <summary>Synchrone Entsorgung für DI-Container, die nur <see cref="IDisposable"/> unterstützen:
    /// blockiert auf die kontrollierte asynchrone Beendigung (best effort beim Anwendungsshutdown).</summary>
    public void Dispose()
    {
        try
        {
            DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // Beim Shutdown ist die Entsorgung best effort; der Prozess endet ohnehin.
        }
    }

    /// <summary>Beendet alle Hosts kontrolliert (Token-Widerruf, Prozessende).</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        List<HostEntry> entries;
        lock (_sync)
        {
            entries = _hosts.Values.ToList();
            _hosts.Clear();
        }

        try { _run?.Cancel(); }
        catch (Exception) { }

        foreach (var entry in entries)
        {
            try
            {
                await entry.RunTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Der kontrollierte Abbruch ist best effort; das Token wird in jedem Fall widerrufen.
            }

            try { await entry.Host.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { }
        }

        try { _run?.Dispose(); }
        catch (Exception) { }
    }
}
