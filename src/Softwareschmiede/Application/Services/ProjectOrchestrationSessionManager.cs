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
    private readonly TimeSpan? _sessionDisposeTimeout;
    private readonly TimeSpan? _tokenRevocationTimeout;
    private readonly TimeSpan _shutdownPerHostDisposeBudget;
    private readonly TimeSpan _shutdownTotalDisposeBudget;
    private readonly ProjectOrchestrationPluginSwitchCoordinator _pluginSwitch = new();
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly ProjectOrchestrationHostRegistry _hostRegistry;
    private readonly ProjectOrchestrationRecoverySupervisor _recoverySupervisor;
    private readonly TimeSpan? _turnTimeout;
    private readonly TimeSpan? _eventBatchCollectionWindow;
    private readonly Func<string, Task>? _hostCleanupFailureHook;
    private readonly SmartOrchestrationRuntimeStatus? _runtimeStatus;
    private readonly TimeSpan? _watchdogInterval;
    private readonly Task? _watchdogTask;
    private readonly Dictionary<Guid, int> _watchdogUnhealthyTicks = [];
    private bool _disposed;
    private int _pendingWorkRescanInvocationCount;

    /// <summary>Produktiver Takt des periodischen Orchestrierungs-Watchdogs. Das Intervall liegt
    /// weit unter jeder fachlich spürbaren Verzögerung und weit über jeder datenbankseitigen
    /// Lastrelevanz — der Takt ist im Leerlauf eine einzige gruppierte Abfrage. Die produktive
    /// DI-Registrierung übergibt ihn ausdrücklich; testseitig erzeugte Manager lassen den
    /// Watchdog aus Determinismusgründen deaktiviert oder takten ihn kurz.</summary>
    public static readonly TimeSpan DefaultWatchdogInterval = TimeSpan.FromSeconds(60);

    /// <summary>Anzahl aufeinanderfolgender Watchdog-Takte mit anhaltendem Fehlzustand eines
    /// Projekts, ab der die erfolglose Wiederbelebung als verwertbare Anwender-Meldung eskaliert
    /// (produktiv: fünf Minuten Dauerversagen statt Schweigen).</summary>
    private const int HostContinuityEscalationTickThreshold = 5;

    /// <summary>Testseitig injizierbarer transienter Fehler am Eingang des pending-Rescans.
    /// Der Produktivcode setzt ihn niemals; dadurch lässt sich der recoveryfeste Wiederanstoß
    /// ohne Datenbankmanipulation deterministisch prüfen.</summary>
    internal Func<int, CancellationToken, Task>? PendingWorkRescanFailureHook { get; set; }

    /// <summary>Testseitig injizierbarer transienter Einzelprojekt-Fehler des Wiederanstoßpfads.
    /// Der Produktivcode setzt ihn niemals; dadurch lässt sich prüfen, dass projektbezogene
    /// Teilausfälle den begrenzten Recovery-Requeue auslösen statt verschluckt zu werden.</summary>
    internal Func<Guid, CancellationToken, Task>? ResumeProjectFailureHook { get; set; }

    /// <summary>Testseitig injizierbare verkürzte Backoff-Basis neu erzeugter Hosts.
    /// Der Produktivcode setzt sie niemals; sie wird bei der Host-Erzeugung gelesen.</summary>
    internal TimeSpan? HostMinimumErrorBackoffOverride { get; set; }

    /// <summary>Testseitig verstellbarer Faktor der watchdog-seitigen harten Turn-Kappe
    /// (Vielfaches der Turn-Frist, ab der ein Turn als blockiert abgebrochen wird).
    /// Der Produktivcode setzt ihn niemals; produktiv gilt der Faktor zwei.</summary>
    internal double WatchdogTurnHardCapFactor { get; set; } = 2.0;

    /// <summary>Testseitig injizierbare unerwartete Ausnahme unmittelbar nach dem Begin der
    /// Pluginwechsel-Zustandsmaschine (nach der Entfernung der Alt-Hosts aus der Tabelle).
    /// Der Produktivcode setzt ihn niemals; dadurch lässt sich der State-Failsafe prüfen, der den
    /// Koordinator auch bei einer unerwarteten Ausnahme vor dem regulären Ausgang wieder in den
    /// stabilen Zustand überführt statt ihn permanent non-Stable zu belassen.</summary>
    internal Func<CancellationToken, Task>? PluginSwitchPostBeginFailureHook { get; set; }

    private object Sync => _pluginSwitch.Sync;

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
    /// <param name="runtimeStatus">Sichtbarer Laufzeitstatus der smarten Orchestrierung, in den der
    /// projektbezogene Quarantänezustand als unabhängige Fehlerquelle gespiegelt wird;
    /// <see langword="null"/> (nur Tests) deaktiviert diese Spiegelung.</param>
    /// <param name="shutdownPerHostDisposeBudget">Harte Zeitkappe der Einzel-Host-Entsorgung beim
    /// Anwendungsshutdown; <see langword="null"/> nutzt die produktiven 15 Sekunden.</param>
    /// <param name="shutdownTotalDisposeBudget">Hartes Gesamtbudget des Wartens auf alle
    /// Host-Entsorgungen beim Anwendungsshutdown; <see langword="null"/> nutzt die produktiven
    /// 30 Sekunden.</param>
    /// <param name="sessionDisposeTimeout">Harte Zeitkappe der Session-Entsorgung je Host
    /// (nur Tests; <see langword="null"/> nutzt den produktiven Host-Standard).</param>
    /// <param name="tokenRevocationTimeout">Harte Zeitkappe des Tokenwiderrufs je Host
    /// (nur Tests; <see langword="null"/> nutzt den produktiven Host-Standard).</param>
    /// <param name="turnTimeout">Verbindliche Turn-Frist der Hosts: ein Agenten-Turn ohne
    /// quittiertes Turn-Ende wird danach kontrolliert beendet (Neuaufbau mit Unsicherheitsmarker);
    /// <see langword="null"/> nutzt den produktiven Host-Standard von zehn Minuten.</param>
    /// <param name="watchdogInterval">Takt des periodischen Watchdogs (Wiederbelebung verstorbener
    /// und turn-blockierter Hosts, Wiederanstoß liegengebliebener durabler Arbeit, Eskalation
    /// dauerhaft erfolgloser Verarbeitung). <see langword="null"/> deaktiviert den Watchdog —
    /// die produktive Registrierung übergibt ausdrücklich 60 Sekunden; Tests steuern den Takt
    /// gezielt oder lassen ihn aus Determinismusgründen deaktiviert.</param>
    /// <param name="hostCleanupFailureHook">Testseitige Fehler-Injektion in den host-seitigen
    /// Fehlerbehandlungs-/Cleanup-Pfad (wird den Hosts durchgereicht; der Produktivcode übergibt
    /// ihn niemals).</param>
    /// <param name="eventBatchCollectionWindow">Fest begrenztes Sammelfenster frischer Ereignisse
    /// vor der Batchbildung; <see langword="null"/> nutzt den produktiven Host-Standard von zwei
    /// Sekunden. Die Injektion dient deterministischen Tests; es gibt keine Anwenderkonfiguration.</param>
    public ProjectOrchestrationSessionManager(
        IServiceScopeFactory scopeFactory,
        IOrchestrationMcpServer mcpServer,
        IOrchestrationAgentBackendFactory backendFactory,
        ILoggerFactory loggerFactory,
        ILogger<ProjectOrchestrationSessionManager> logger,
        string? sessionRootBase = null,
        TimeSpan? hostIdleWaitInterval = null,
        TimeSpan? hostSwitchTerminationTimeout = null,
        TimeSpan? pluginSwitchTotalBudget = null,
        SmartOrchestrationRuntimeStatus? runtimeStatus = null,
        TimeSpan? shutdownPerHostDisposeBudget = null,
        TimeSpan? shutdownTotalDisposeBudget = null,
        TimeSpan? sessionDisposeTimeout = null,
        TimeSpan? tokenRevocationTimeout = null,
        TimeSpan? turnTimeout = null,
        TimeSpan? watchdogInterval = null,
        Func<string, Task>? hostCleanupFailureHook = null,
        TimeSpan? eventBatchCollectionWindow = null)
    {
        _scopeFactory = scopeFactory;
        _mcpServer = mcpServer;
        _backendFactory = backendFactory;
        _loggerFactory = loggerFactory;
        _logger = logger;
        _turnTimeout = turnTimeout;
        _eventBatchCollectionWindow = eventBatchCollectionWindow;
        _hostCleanupFailureHook = hostCleanupFailureHook;
        _runtimeStatus = runtimeStatus;
        _watchdogInterval = watchdogInterval;
        _hostIdleWaitInterval = hostIdleWaitInterval;
        _hostSwitchTerminationTimeout = hostSwitchTerminationTimeout ?? DefaultHostSwitchTerminationTimeout;
        _pluginSwitchTotalBudget = pluginSwitchTotalBudget ?? DefaultPluginSwitchTotalBudget;
        _shutdownPerHostDisposeBudget = shutdownPerHostDisposeBudget ?? ShutdownPerHostDisposeBudget;
        _sessionDisposeTimeout = sessionDisposeTimeout;
        _tokenRevocationTimeout = tokenRevocationTimeout;
        _shutdownTotalDisposeBudget = shutdownTotalDisposeBudget ?? ShutdownTotalDisposeBudget;
        _sessionRootBase = sessionRootBase ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Softwareschmiede", "orchestration-sessions");
        _hostRegistry = new ProjectOrchestrationHostRegistry(_pluginSwitch, CreateHost, logger);
        _recoverySupervisor = new ProjectOrchestrationRecoverySupervisor(
            _pluginSwitch,
            _lifetimeCancellation,
            logger,
            (rescanCt, excludedProjectIds, bypass) => RunPendingWorkRescanAsync(rescanCt, excludedProjectIds, bypass),
            runtimeStatus,
            async (projectIds, resolverCt) =>
            {
                // Namensauflösung der quarantänierten Projekte für die sichtbare Diagnose:
                // rein lesend, in einem eigenen Scope, ohne jeden Seiteneffekt auf den
                // Orchestrierungszustand.
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                return await db.Projects.AsNoTracking()
                    .Where(x => projectIds.Contains(x.Id))
                    .OrderBy(x => x.Name)
                    .Select(x => x.Name)
                    .ToListAsync(resolverCt).ConfigureAwait(false);
            });

        // Der periodische Watchdog läuft ab der Erzeugung unter dem Lebenszyklustoken des
        // Managers, sofern ein Takt übergeben wurde. Er ist bewusst zustandsarm und je Takt
        // vollständig fehlerkapselt; ob er etwas zu tun hat, entscheidet jeder Takt frisch
        // anhand des globalen Verarbeitungsmodus.
        if (_watchdogInterval is not null)
            _watchdogTask = Task.Run(RunWatchdogLoopAsync, CancellationToken.None);
    }

    /// <summary>Die Anzahl aktuell laufender Hosts (diagnostisch/testbar).</summary>
    public int ActiveHostCount => _hostRegistry.ActiveCount;

    /// <summary>Der aktuelle Zustand der Pluginwechsel-Zustandsmaschine (diagnostisch/testbar).</summary>
    public OrchestrationPluginSwitchState SwitchState => _pluginSwitch.State;

    /// <summary>Ob aktuell ein Pluginwechsel läuft und neue Hoststarts zentral gesperrt sind.</summary>
    public bool IsPluginSwitchInProgress => _pluginSwitch.IsInProgress;

    /// <summary>Momentaufnahme der Merkliste während des Wechsels unterdrückter Projekt-Benachrichtigungen (diagnostisch/testbar).</summary>
    public IReadOnlyList<Guid> GetSuppressedIngestProjectIds() => _pluginSwitch.GetSuppressedIngestProjectIds();

    /// <summary>Momentaufnahme der Abschlussliste der durch den Wechsel beendeten Projekte mit ihrem Beendigungsausgang (diagnostisch/testbar).</summary>
    public IReadOnlyList<(Guid ProjectId, string Outcome)> GetTerminatedSwitchProjects() => _pluginSwitch.GetTerminatedSwitchProjects();

    /// <summary>Momentaufnahme aller Projekte, deren Alt-Host nicht nachweisbar beendet werden
    /// konnte und deshalb projektbezogen gegen jeden Neustart quarantäniert ist.</summary>
    public IReadOnlyList<ProjectOrchestrationQuarantineSnapshot> GetQuarantinedProjects() => _pluginSwitch.GetQuarantinedProjects();

    /// <summary>Liefert die verständliche Quarantänediagnose eines Projekts oder <see langword="null"/>.</summary>
    public ProjectOrchestrationQuarantineSnapshot? GetQuarantine(Guid projectId) => _pluginSwitch.GetQuarantine(projectId);

    /// <summary>Liefert die aktuelle ACP-SessionId des Projekt-Hosts (diagnostisch/testbar).</summary>
    public string? GetSessionId(Guid projectId) => _hostRegistry.GetSessionId(projectId);

    /// <summary>Liefert einen Momentaufnahme der flüchtigen Host-Laufzeit für die Projekt-UI;
    /// <see langword="null"/>, wenn aktuell kein laufender Host existiert. Die durable SessionId
    /// und der Pausezustand bleiben weiterhin persistierte Datenbankfakten.</summary>
    public ProjectOrchestrationHostRuntimeSnapshot? GetRuntimeSnapshot(Guid projectId)
        => _hostRegistry.GetRuntimeSnapshot(projectId);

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
            var state = await db.Projects.AsNoTracking()
                .Where(x => x.Id == projectId)
                .Select(x => new { Completing = x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing, x.SmartOrchestrationEnabled })
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (state is { Completing: true })
            {
                // Eine alte Session im kontrollierten Abschluss wird nicht wiederbelebt. Das neue
                // Ereignis bleibt durable vorgehalten; erst eine spätere neue Session darf es nach
                // abgeschlossenem Übergang verarbeiten.
                _logger.LogInformation("Ein smartes Ereignis für Projekt {ProjektId} wird nicht zugestellt, weil dort der kontrollierte Abschluss läuft.", projectId);
                return;
            }

            if (state is null or { SmartOrchestrationEnabled: false })
            {
                // Der projektbezogene Schalter gilt downstream vollständig: Ein deaktiviertes
                // Projekt erzeugt/weckt keinen Host — auch nicht über idempotente Wiederholungen
                // bereits aufgenommener Ereignisse, die die Ingestion-Schalterprüfung passieren.
                // Die durable Aufnahme bleibt erhalten; die Verarbeitung setzt erst nach der
                // Reaktivierung wieder ein. Das Pausieren ist der Normalzustand und wird daher
                // nicht als Ablehnungsereignis im Audit vermerkt.
                _logger.LogInformation("Ein smartes Ereignis für Projekt {ProjektId} wird nicht zugestellt, weil die smarte Orchestrierung dieses Projekts deaktiviert ist.", projectId);
                return;
            }
        }

        if (!TryEnsureHostForIngest(projectId, out var host))
        {
            _logger.LogInformation("Die Ereignis-Benachrichtigung für Projekt {ProjektId} wird während des Pluginwechsels unterdrückt und in der Merkliste vorgehalten.", projectId);
            return;
        }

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

        if (!TryEnsureHostForIngest(projectId, out var host))
        {
            _logger.LogInformation("Die Zwischenprompt-Benachrichtigung für Projekt {ProjektId} wird während des Pluginwechsels unterdrückt und in der Merkliste vorgehalten.", projectId);
            return;
        }

        host.NotifyEventsAvailable();
    }

    /// <summary>Prüft atomar unter derselben Sperre wie die Hostregistrierung, ob ein Ingest-Host
    /// erzeugt bzw. geweckt werden darf. Während eines Pluginwechsels wird die Projekt-ID stattdessen
    /// sofort in die Merkliste aufgenommen. Dadurch ist ausgeschlossen, dass eine Benachrichtigung die
    /// Unterdrückungsprüfung passiert und ihr Host erst nach Entfernung der Alt-Hosts registriert wird.</summary>
    private bool TryEnsureHostForIngest(Guid projectId, out ProjectOrchestrationSessionHost host)
    {
        host = EnsureHost(projectId, allowDuringPluginSwitch: false)!;
        return host is not null;
    }

    /// <summary>Weckt einen bereits vorhandenen Host nach projektbezogenen Steueränderungen
    /// (insbesondere Pausenende). Es wird bewusst kein neuer Host erzeugt: Ohne durable Arbeit
    /// oder bestehende Session darf eine reine Steueränderung keine Orchestrierung starten.</summary>
    public void NotifyExistingHost(Guid projectId)
    {
        if (_hostRegistry.TryGetActiveHost(projectId, out var host))
            host!.NotifyEventsAvailable();
    }

    /// <summary>Stößt die Fortsetzung eines reaktivierten Projekts an: Durable vorgehaltene
    /// Ereignisse und eine persistierte Session werden über den normalen Ingest-Wiederanstoß
    /// wieder aufgenommen. Während der Deaktivierung wurde weder ein Host erzeugt noch ein
    /// Batch zugestellt; die Fortsetzung erfolgt daher hier gezielt und ohne Anwendungsneustart.
    /// Der Aufruf ist idempotent und bei weiterhin deaktiviertem Projekt wirkungslos. Ohne
    /// durable Arbeit oder persistierte Session ist auch die Reaktivierung selbst kein
    /// Wecksignal — eine reine Steueränderung startet keine Orchestrierung.</summary>
    public async Task NotifyProjectReactivatedAsync(Guid projectId, CancellationToken ct = default)
    {
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var hasSession = await db.Projects.AsNoTracking()
                .Where(x => x.Id == projectId)
                .Select(x => x.OrchestrationSessionId != null)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            var hasWork = hasSession
                || await db.ProjectOrchestrationEvents.AsNoTracking()
                    .AnyAsync(x => x.ProjectId == projectId
                        && (x.Status == ProjectOrchestrationEventStatus.Pending
                            || x.Status == ProjectOrchestrationEventStatus.Delivered
                            || x.Status == ProjectOrchestrationEventStatus.Processing), ct).ConfigureAwait(false)
                || await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .AnyAsync(x => x.ProjectId == projectId
                        && (x.Status == ProjectOrchestrationUserPromptStatus.Pending
                            || x.Status == ProjectOrchestrationUserPromptStatus.Processing), ct).ConfigureAwait(false);
            if (!hasWork)
            {
                _logger.LogDebug("Die Reaktivierung der smarten Orchestrierung für Projekt {ProjektId} stößt keine Fortsetzung an, weil weder durable Arbeit noch eine persistierte Session vorliegt.", projectId);
                return;
            }
        }

        await ResumeProjectIngestAsync(projectId, ct).ConfigureAwait(false);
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
            if (host is null)
            {
                _logger.LogInformation("Der kontrollierte Abschluss für Projekt {ProjektId} erzeugt während eines Pluginwechsels keinen neuen Host außerhalb der Übergangskontrolle; der persistente Abschlusszustand bleibt erhalten und wird nach dem Übergang erneut angestoßen.", projectId);
                continue;
            }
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
    /// <param name="targetPluginId">Die Ziel-Plugin-ID des Übergangs.</param>
    /// <param name="ct">Abbruchtoken des Übergangs.</param>
    /// <param name="restartSessionsUsingTargetPlugin">Bei <see langword="true"/> werden zusätzlich
    /// die Hosts beendet, die bereits das Ziel-Plugin verwenden. Das ist der kontrollierte
    /// Erneuerungspfad für plugin-interne wirksame Startkonfiguration (z. B. eine geänderte
    /// Devin-Executable); die Auswahl selbst bleibt unverändert und wird nach dem atomaren
    /// Einstellungs-Commit erneut geschrieben.</param>
    public async Task<OrchestrationPluginSwitchBeginResult> BeginPluginSwitchAsync(
        string targetPluginId,
        CancellationToken ct = default,
        bool restartSessionsUsingTargetPlugin = false)
    {
        if (string.IsNullOrWhiteSpace(targetPluginId))
            throw new ArgumentException("Die Ziel-Plugin-ID des Wechsels darf nicht leer sein.", nameof(targetPluginId));
        targetPluginId = targetPluginId.Trim();

        // Fail-closed bei bestehender Quarantäne: Solange für irgendein Projekt ein Alt-Host
        // unbewiesen beendet ist, darf kein erneuter Wechsel als erfolgreich committet werden —
        // die quarantänierten Hosts sind aus der aktiven Registry entfernt und würden vom
        // Beendigungsnachweis dieses Wechsels nicht mehr erfasst. Die zentrale Invariante
        // „Auswahl erst nach erfolgreichem nachweisbarem Ende aller alten Sessions schreiben"
        // gilt daher auch für jeden Retry: Der Wechsel wird mit verständlichem Grund abgelehnt,
        // bis der Quarantäne-Reaper das Ende nachträglich nachgewiesen und die Sperre aufgehoben hat.
        var quarantinedAtBegin = GetQuarantinedProjects();
        if (quarantinedAtBegin.Count > 0)
        {
            _logger.LogWarning("Der Pluginwechsel auf '{ZielPlugin}' wird abgelehnt: Für {Anzahl} Projekt(e) steht der nachweisbare Beendigungsnachweis eines früheren Alt-Hosts noch aus (Quarantäne).", targetPluginId, quarantinedAtBegin.Count);
            return new OrchestrationPluginSwitchBeginResult(false,
            [
                "Der Pluginwechsel kann derzeit nicht durchgeführt werden: Für mindestens ein Projekt steht noch der Nachweis aus, dass eine frühere Orchestrierungs-Session vollständig beendet wurde. Dieser Nachweis wird im Hintergrund automatisch wiederholt; bitte versuchen Sie den Wechsel erneut, sobald die Blockade aufgehoben ist.",
            ]);
        }

        // Failsafe der Zustandsmaschine: Sobald der Begin einmal erfolgt ist, darf der Koordinator
        // bei einer unerwarteten Ausnahme vor dem regulären Ausgang niemals permanent non-Stable
        // verbleiben — sonst wären alle künftigen Hoststarts gesperrt und jeder folgende
        // Moduswechsel schlüge mit „Es läuft bereits ein Pluginwechsel" fehl. Der Failsafe
        // quarantäniert nicht nachweisbar beendete Alt-Hosts (kein Parallelbetrieb) und stößt den
        // Wiederanstoß ausschließlich über die reguläre Rollback-/Recovery-Semantik an.
        List<KeyValuePair<Guid, ProjectOrchestrationHostEntry>>? affected = null;
        var switchBegun = false;
        try
        {
            lock (Sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _pluginSwitch.Begin(targetPluginId);
                switchBegun = true;
                affected = _hostRegistry.RemoveActiveHostsNotMatching(host =>
                    restartSessionsUsingTargetPlugin
                        ? false
                        : HostMatchesTargetPlugin(host, targetPluginId));
            }

            _logger.LogInformation("Pluginwechsel auf '{ZielPlugin}' eingeleitet; {Anzahl} bestehende Hosts werden kontrolliert beendet.", targetPluginId, affected.Count);
            if (affected.Count == 0)
            {
                return OrchestrationPluginSwitchBeginResult.Completed;
            }

            if (PluginSwitchPostBeginFailureHook is { } postBeginFailureHook)
                await postBeginFailureHook(ct).ConfigureAwait(false);

            using var budgetCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budgetCancellation.CancelAfter(_pluginSwitchTotalBudget);
            var terminations = affected
                .Select(pair => TerminateHostForPluginSwitchAsync(pair.Key, pair.Value, budgetCancellation.Token))
                .ToArray();
            try
            {
                // Defense-in-depth: Das Warten auf alle Beendigungen ist selbst hart begrenzt
                // (Gesamtbudget plus einer knappen Zugabe für die bereits intern gekappten
                // erzwungenen Restpfade). Kehrt eine Beendigungsaufgabe selbst dann nicht zurück,
                // endet der Pluginwechsel dennoch verbindlich — die noch offenen Aufgaben werden
                // unten als „timeout-unresolved" erfasst, quarantäniert und zurückgerollt, statt
                // den Übergang permanent non-stable hängen zu lassen.
                var whenAll = Task.WhenAll(terminations);
                var allCompleted = await Task.WhenAny(whenAll, Task.Delay(_pluginSwitchTotalBudget + TimeSpan.FromSeconds(30))).ConfigureAwait(false);
                if (allCompleted == whenAll)
                    await whenAll.ConfigureAwait(false);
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

            _pluginSwitch.RecordTerminationOutcomes(outcomes);

            foreach (var outcome in outcomes.OrderBy(x => x.ProjectId))
            {
                _logger.LogInformation("Pluginwechsel-Beendigung: Projekt {ProjektId} → {Ausgang}.", outcome.ProjectId, outcome.Outcome);
            }

            var unresolvedOutcomes = outcomes
                .Where(x => x.Outcome is not ("controlled" or "timeout-kill"))
                .ToArray();
            if (unresolvedOutcomes.Length > 0)
            {
                var affectedByProject = affected.ToDictionary(x => x.Key, x => x.Value);
                foreach (var unresolved in unresolvedOutcomes)
                {
                    if (!affectedByProject.TryGetValue(unresolved.ProjectId, out var quarantinedEntry))
                        continue;
                    _pluginSwitch.Quarantine(unresolved.ProjectId, quarantinedEntry, unresolved.Outcome);
                    _logger.LogError("Projekt {ProjektId} ist nach dem Beendigungsausgang '{Ausgang}' quarantäniert: Der Alt-Host ist möglicherweise noch aktiv; ein neuer Host für dasselbe Projekt wird erst nach einem nachträglich nachgewiesenen Ende wieder zugelassen.",
                        unresolved.ProjectId, unresolved.Outcome);
                }

                _recoverySupervisor.EnsureQuarantineReaper();
                _logger.LogWarning("Der Pluginwechsel auf '{ZielPlugin}' schlägt fehl: {Anzahl} Hosts konnten nicht nachweisbar beendet werden oder ihr Beendigungsnachweis ist unvollständig; die bisherige Auswahl bleibt wirksam und nur nachweisbar beendete Projekte werden unter ihr wieder angestoßen.", targetPluginId, unresolvedOutcomes.Length);
                await RollbackPluginSwitchAsync(CancellationToken.None).ConfigureAwait(false);
                return new OrchestrationPluginSwitchBeginResult(false,
                [
                    "Der Pluginwechsel konnte nicht abgeschlossen werden: Mindestens eine bestehende Orchestrierungs-Session konnte innerhalb des Zeitbudgets nicht nachweisbar beendet werden. Die bisherige Plugin-Auswahl bleibt unverändert wirksam; beendete Sessions werden unter ihr wieder angestoßen.",
                ]);
            }

            return OrchestrationPluginSwitchBeginResult.Completed;
        }
        catch
        {
            if (switchBegun)
                await FailsafeAbortPluginSwitchAsync(affected, targetPluginId).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Failsafe-Ausgang eines nach dem Begin unerwartet abgebrochenen Pluginwechsels:
    /// Alle bereits aus der Host-Tabelle entfernten Alt-Hosts, deren Ende nicht nachweisbar ist
    /// (Schleife läuft noch oder der Teardown-Nachweis ist unvollständig), werden quarantäniert,
    /// damit für dasselbe Projekt niemals ein paralleler neuer Host entsteht. Danach wird der
    /// reguläre Fehlschlag-Rollback ausgeführt — er respektiert die Quarantäne und stößt nur
    /// nachweisbar freie Projekte unter der unveränderten Auswahl wieder an. Die Methode ist
    /// idempotent: Ist der Übergang bereits regulär abgeschlossen, ist der Rollback ein No-op.</summary>
    private async Task FailsafeAbortPluginSwitchAsync(
        IReadOnlyList<KeyValuePair<Guid, ProjectOrchestrationHostEntry>>? affected,
        string targetPluginId)
    {
        if (affected is not null)
        {
            foreach (var pair in affected)
            {
                var entry = pair.Value;
                var endProven = entry.RunTask.IsCompleted
                    && entry.Host.PluginSwitchTeardownEvidence?.IsReliable == true;
                if (endProven)
                    continue;
                // Der Alt-Host ist möglicherweise noch aktiv (etwa weil seine Beendigungsaufgabe
                // noch läuft oder nie gestartet wurde): Quarantäne statt Parallelbetrieb. Ein
                // nachträglich nachgewiesenes Ende hebt die Quarantäne über den Reaper wieder auf.
                _pluginSwitch.Quarantine(pair.Key, entry, "failsafe-unproven");

                // Wurde die Beendigung dieses Hosts niemals angestoßen (Ausnahme vor oder während
                // der Beendigungsaufsetzung), holt der Failsafe sie best-effort nach — sonst liefe
                // der aus der Tabelle entfernte Alt-Host unbegrenzt weiter und die Quarantäne wäre
                // permanent. Bereits laufende Beendigungsaufgaben werden nicht verdoppelt; der
                // Wiedereintritt in die hostseitige Beendigung ist ohnehin idempotent abgesichert.
                if (!entry.Host.IsPluginSwitchTerminationRequested)
                {
                    var projectId = pair.Key;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await TerminateHostForPluginSwitchAsync(projectId, entry, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception terminationEx)
                        {
                            _logger.LogError(terminationEx, "Die Failsafe-Nachbeendigung des Alt-Hosts von Projekt {ProjektId} ist fehlgeschlagen; die Quarantäne bleibt bestehen.", projectId);
                        }
                    });
                }
            }

            if (_pluginSwitch.HasQuarantinedProjects)
                _recoverySupervisor.EnsureQuarantineReaper();
        }

        try
        {
            await RollbackPluginSwitchAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Der Rollback selbst fängt Fehler des Wiederanstoßes intern ab und schließt die
            // Zustandsmaschine in finally — dieser Catch ist lediglich die letzte Absicherung,
            // damit die Ausnahme des Failsafes die ursprüngliche Ausnahme niemals überdeckt.
            _logger.LogError(ex, "Der Failsafe-Rollback des Pluginwechsels auf '{ZielPlugin}' ist selbst fehlgeschlagen.", targetPluginId);
        }

        _logger.LogError("Der Pluginwechsel auf '{ZielPlugin}' wurde nach einer unerwarteten Ausnahme über den Failsafe abgesichert; nicht nachweisbar beendete Hosts bleiben quarantäniert.", targetPluginId);
    }

    /// <summary>Schließt den Pluginwechsel nach dem atomaren Schreiben der Zielauswahl ab:
    /// zweistufiger deterministischer Wiederanstoß (Merkliste unterdrückter Benachrichtigungen,
    /// danach vollständiger idempotenter pending-Rescan) unter der nun wirksamen Zielauswahl.
    /// Erst nach Abschluss beider Stufen wird die Sperrung aufgehoben und der Übergang ist wieder
    /// stabil. Neue Hosts entstehen dabei ausschließlich mit dem Ziel-Backend; wegen der
    /// Plugin-Bindung wird niemals eine pluginfremde Session geladen.</summary>
    public async Task CommitPluginSwitchAsync(CancellationToken ct = default)
    {
        _pluginSwitch.BeginCommitSelection();

        string? target;
        var scheduleRecovery = false;
        try
        {
            await ResumeAfterPluginSwitchAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Der atomar geschriebene Auswahlstand ist bereits führend. Ein Fehler des
            // Wiederanstoßes darf die Zustandsmaschine niemals dauerhaft verklemmen; zugleich
            // darf durable pending Arbeit nicht vom Zufall eines neuen Ereignisses abhängen.
            // Deshalb wird nach dem geordneten Stable-Übergang ein begrenzter Recovery-Requeue
            // unter dem Manager-Lebenszyklustoken angestoßen.
            scheduleRecovery = true;
            _logger.LogError(ex, "Der deterministische Wiederanstoß nach dem Pluginwechsel-Commit ist fehlgeschlagen; der Übergang wird abgeschlossen und der pending-Rescan kontrolliert erneut angestoßen.");
        }
        finally
        {
            target = _pluginSwitch.Complete();
        }

        if (scheduleRecovery)
            _recoverySupervisor.SchedulePendingWorkRecoveryRequeue("Pluginwechsel-Commit");
        _logger.LogInformation("Der Pluginwechsel auf '{ZielPlugin}' wurde abgeschlossen; betroffene Projekte wurden unter der Zielauswahl wieder angestoßen.", target);
    }

    /// <summary>Führt den aktiven Fehlschlag-Rollback des Pluginwechsels aus: denselben
    /// zweistufigen Wiederaufnahmeweg (Merkliste + vollständiger idempotenter pending-Rescan)
    /// unter der unveränderten bisherigen Plugin-Auswahl, ohne dass ein App-Neustart oder ein
    /// neues Ereignis erforderlich wäre. Die Sperrung neuer Starts bleibt bis zum Abschluss des
    /// Wiederanstoßes wirksam; erst danach ist der Übergang wieder stabil unter alter Auswahl.</summary>
    public async Task RollbackPluginSwitchAsync(CancellationToken ct = default)
    {
        if (!_pluginSwitch.IsInProgress)
            return;

        var scheduleRecovery = false;
        try
        {
            await ResumeAfterPluginSwitchAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            scheduleRecovery = true;
            _logger.LogError(ex, "Der deterministische Wiederanstoß im Fehlschlag-Rollback ist fehlgeschlagen; die Startsperre wird geordnet aufgehoben und der pending-Rescan kontrolliert erneut angestoßen.");
        }
        finally
        {
            _pluginSwitch.Complete();
        }

        if (scheduleRecovery)
            _recoverySupervisor.SchedulePendingWorkRecoveryRequeue("Pluginwechsel-Rollback");
        _logger.LogInformation("Der Fehlschlag-Rollback des Pluginwechsels wurde abgeschlossen; betroffene Projekte wurden unter der unveränderten bisherigen Auswahl wieder angestoßen.");
    }

    /// <summary>Der gemeinsame zweistufige Wiederanstoß nach Commit und Fehlschlag-Rollback:
    /// Stufe a stößt jede Merklisten-Projekt-ID erneut über den normalen Ingest-Pfad an und leert
    /// die Merkliste; Stufe b führt den vollständigen idempotenten pending-Rescan als
    /// Sicherheitsnetz-Invariante aus. Die Sperrung bleibt während beider Stufen wirksam, sodass
    /// zu keinem Zeitpunkt Parallelität desselben Projekts oder beider Plugins entsteht.</summary>
    private async Task ResumeAfterPluginSwitchAsync(CancellationToken ct)
    {
        IReadOnlyList<Guid> suppressed;
        HashSet<Guid> unprovenTerminationProjectIds;
        lock (Sync)
        {
            _pluginSwitch.BeginRebuildPending();
            unprovenTerminationProjectIds = _pluginSwitch.GetUnprovenTerminationProjectIds();
            suppressed = _pluginSwitch.TakeSuppressedForResume(unprovenTerminationProjectIds);
        }

        var suppressedFailures = 0;
        foreach (var projectId in suppressed)
        {
            try
            {
                await ResumeProjectIngestAsync(projectId, ct, bypassPluginSwitch: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Verbleibende Host-Neustartfehler einzelner Projekte werden best-effort
                // protokolliert, aber niemals still verschluckt: Sie werden nach dem
                // vollständigen Durchlauf aggregiert nach oben gemeldet, damit der
                // begrenzte Recovery-Requeue des Commit-/Rollback-Pfads erneut läuft.
                suppressedFailures++;
                _logger.LogError(ex, "Der Wiederanstoß des unterdrückten Projekts {ProjektId} nach dem Pluginwechsel ist fehlgeschlagen; der durable Stand bleibt erhalten.", projectId);
            }
        }

        _pluginSwitch.ClearSuppressed();

        // Der Rescan ist Teil des Übergangs selbst: Er muss die Startsperre passieren dürfen
        // (bypassPluginSwitch), sonst würde er die Projekte erneut in die Merkliste eintragen,
        // statt sie jetzt deterministisch unter der wirksamen Auswahl wieder anzustoßen.
        // Einzelprojekt-Fehler des Rescans werden dort aggregiert als Ausnahme gemeldet.
        await RunPendingWorkRescanAsync(ct, unprovenTerminationProjectIds, bypassPluginSwitch: true).ConfigureAwait(false);

        if (suppressedFailures > 0)
            throw new InvalidOperationException($"Der Wiederanstoß von {suppressedFailures} unterdrückten Projekten nach dem Pluginwechsel ist fehlgeschlagen; der durable pending-Stand bleibt erhalten und wird über den Recovery-Requeue erneut angestoßen.");
    }

    /// <summary>Der normale Ingest-Wiederanstoß eines einzelnen Projekts ohne Unterdrückungslogik:
    /// wie bei einer frischen Ereignis-Benachrichtigung wird — sofern kein kontrollierter
    /// Abschluss läuft — genau ein Host sichergestellt und geweckt. Der Pfad ist idempotent,
    /// weil die Zustellung dedupliziert und bereits zugestellte Batches nicht erneut öffnet.</summary>
    private async Task ResumeProjectIngestAsync(Guid projectId, CancellationToken ct, bool bypassPluginSwitch = false)
    {
        if (ResumeProjectFailureHook is { } projectFailureHook)
            await projectFailureHook(projectId, ct).ConfigureAwait(false);
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
            return;

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var state = await db.Projects.AsNoTracking()
                .Where(x => x.Id == projectId)
                .Select(x => new { Completing = x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing, x.SmartOrchestrationEnabled })
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (state is null or { Completing: true })
                return;
            if (!state.SmartOrchestrationEnabled)
            {
                // Deaktivierte Projekte werden für ereignisgetriebene Arbeit nicht wieder
                // angestoßen: Ihr durable vorgehaltener Ereignisbestand bleibt erhalten und wird
                // erst nach der Reaktivierung fortgesetzt. Ausnahme konsistent zur Host-internen
                // Zwischenprompt-Ausnahme: Liegt ein vorgehaltener oder unterbrochener
                // Benutzer-Zwischenprompt vor (eine ausdrückliche Anwenderaktion), wird der Host
                // geweckt, damit dieser Prompt zugestellt werden kann. Die ereignisgetriebene
                // Zustellung bleibt dabei vollständig gesperrt — das frische Schalter-Gate in der
                // Batch-Vorbereitung des Hosts verhindert jedes Bündeln/Zustellen von Ereignissen,
                // auch wenn zusätzlich vorgehaltene Ereignisse existieren.
                var hasUserPromptWork = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .AnyAsync(x => x.ProjectId == projectId
                        && (x.Status == ProjectOrchestrationUserPromptStatus.Pending
                            || x.Status == ProjectOrchestrationUserPromptStatus.Processing), ct).ConfigureAwait(false);
                if (!hasUserPromptWork)
                    return;
            }
        }

        var host = EnsureHost(projectId, allowDuringPluginSwitch: bypassPluginSwitch);
        if (host is null)
            return;
        host.NotifyEventsAvailable();
    }

    /// <summary>Periodischer Watchdog der Verarbeitungskontinuität. Er läuft unabhängig von
    /// jedem externen Ereignis und je Takt vollständig fehlergekapselt — ein Fehler im Watchdog
    /// selbst beendet ihn niemals lautlos. Der erste Takt erfolgt nach einem Intervall, damit
    /// die Startphase der Anwendung ungestört bleibt.</summary>
    private async Task RunWatchdogLoopAsync()
    {
        try
        {
            while (!_lifetimeCancellation.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_watchdogInterval!.Value, _lifetimeCancellation.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await RunWatchdogTickAsync(_lifetimeCancellation.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Der Takt ist als Ganzes gekapselt: Ein nicht enumerierbarer Fehler beendet
                    // den Watchdog niemals — er wäre sonst selbst ein stiller Kontinuitätsverlust.
                    _logger.LogError(ex, "Ein Watchdog-Takt der Orchestrierung ist fehlgeschlagen; der nächste Takt folgt turnusgemäß.");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Orchestrierungs-Watchdog endete durch einen Fehler außerhalb der Takt-Absicherung.");
        }
    }

    /// <summary>Ein einzelner Watchdog-Takt: (a) liegengebliebene durable Arbeit über den
    /// etablierten, schalterbewussten pending-Rescan erneut anstoßen — er belebt zugleich
    /// verstorbene Hosts, weil die Registry verwaiste Einträge beim erneuten Sicherstellen
    /// ersetzt; (b) turn-blockierte Hosts hart abbrechen, deren Turn das schleifeninterne
    /// Timeout hart überzogen hat (Backstop — das Doppelte der Turn-Frist); (c) dauerhaft
    /// erfolglose Verarbeitung projektweise als verwertbare Anwender-Meldung eskalieren.</summary>
    private async Task RunWatchdogTickAsync(CancellationToken ct)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
        {
            // Im klassischen Modus existiert keine Orchestrierungsverarbeitung, die überwacht
            // werden müsste; ein zuvor gemeldeter Kontinuitätszustand verliert seine Grundlage.
            _watchdogUnhealthyTicks.Clear();
            _runtimeStatus?.ClearHostContinuity();
            return;
        }

        try
        {
            await RunPendingWorkRescanAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Einzelprojekt-Fehler aggregiert der Rescan bereits; der periodische Takt ist selbst
            // der Wiederholungsmechanismus — ein zusätzlicher Recovery-Requeue ist nicht nötig.
            _logger.LogWarning(ex, "Der periodische pending-Rescan des Watchdogs ist für einzelne Projekte fehlgeschlagen; der nächste Takt wiederholt ihn.");
        }

        AbortTurnBlockedHosts(ct);
        await EvaluateHostContinuityEscalationAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Backstop gegen turn-blockierte Hosts: Überschreitet ein laufender Turn das
    /// Doppelte der verbindlichen Turn-Frist, hat das schleifeninterne Turn-Timeout versagt —
    /// die Schleife wird kontrolliert abgebrochen, ohne Pluginwechsel-/Abschluss-Semantik zu
    /// setzen. Der durable Stand bleibt vorgehalten; der Folgetakt belebt den Host neu.</summary>
    private void AbortTurnBlockedHosts(CancellationToken ct)
    {
        foreach (var pair in _hostRegistry.GetEntrySnapshots())
        {
            if (ct.IsCancellationRequested)
                return;
            if (pair.Value.RunTask.IsCompleted)
                continue;
            var host = pair.Value.Host;
            var hardCap = TimeSpan.FromTicks((long)(host.TurnTimeout.Ticks * WatchdogTurnHardCapFactor));
            var turnElapsed = host.CurrentTurnElapsed;
            var establishmentElapsed = host.CurrentSessionEstablishmentElapsed;
            TimeSpan? blockedElapsed = null;
            string blockedPhase;
            if (turnElapsed is not null && turnElapsed.Value > hardCap)
            {
                blockedElapsed = turnElapsed;
                blockedPhase = "in einem Turn";
            }
            else if (establishmentElapsed is not null && establishmentElapsed.Value > hardCap)
            {
                blockedElapsed = establishmentElapsed;
                blockedPhase = "in der Session-Etablierung";
            }
            else
            {
                continue;
            }

            // Die Alterswerte stammen aus Stopwatch-Zeitstempeln und damit aus einer monotonen
            // Zeitquelle. Eine Wanduhr-Korrektur kann den Backstop weder vorzeitig auslösen noch
            // eine echte Blockade verstecken.
            _logger.LogError("Der Orchestrierungs-Host für Projekt {ProjektId} ist seit {Dauer} {Phase} blockiert — die schleifeninterne harte Zeitkappe hat nicht gegriffen; die Schleife wird watchdog-seitig kontrolliert abgebrochen und im Folgetakt neu belebt.", pair.Key, blockedElapsed.Value, blockedPhase);
            try
            {
                host.RequestWatchdogAbort();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Der Watchdog-Abbruch des turn-blockierten Hosts für Projekt {ProjektId} ist fehlgeschlagen.", pair.Key);
            }
        }
    }

    /// <summary>Projektweise Eskalationsauswertung (AK5): Ein Projekt gilt in einem Takt als
    /// fehlgeschlagen-verarbeitend, wenn durable Arbeit vorliegt und entweder kein lebendiger
    /// Host existiert (Wiederbelebung blieb erfolglos) oder der Host einen offenen Dauerfehler
    /// trägt. Erst nach mehreren aufeinanderfolgenden betroffenen Takten wird die verwertbare
    /// Anwender-Meldung erzeugt — transiente Einzelfehler (die das Backoff ohnehin heilt)
    /// eskalieren nicht. Gesunde Projekte verlieren ihre Zählung sofort; liegt kein Projekt mehr
    /// über der Schwelle, wird der sichtbare Zustand gelöscht. Deaktivierte Projekte sind
    /// bewusst ruhender Bestand (Schalter-Vorrang) und eskalieren niemals — Ausnahme ist allein
    /// die bestehende Zwischenprompt-Ausnahme.</summary>
    private async Task EvaluateHostContinuityEscalationAsync(CancellationToken ct)
    {
        List<Guid> candidateIds;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var enabledProjectIds = (await db.Projects.AsNoTracking()
                .Where(x => x.SmartOrchestrationEnabled)
                .Select(x => x.Id)
                .ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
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

            // Schalter-Vorrang: Deaktivierte Projekte mit ausschließlich ereignisgetriebener
            // durabler Arbeit sind bewusst ruhender Bestand — keine Fehlverarbeitung. Sie tragen
            // nur über die Zwischenprompt-Ausnahme (ausdrückliche Anwenderaktion) zur Kandidatur bei.
            var eventCandidates = withEvents.Where(x => enabledProjectIds.Contains(x));
            candidateIds = eventCandidates.Union(withUserPrompts).Distinct().ToList();

            // Pausen-Vorrang der Eskalation: Eine aktive Pause ist eine ausdrückliche
            // Anwenderentscheidung und unterbindet seit der Host-Korrektur auch neue automatische
            // Sessionstarts. Bereits zuvor entstandene Fehlerzustände dürfen deshalb nicht weiter
            // als dauerhaft erfolglose automatische Verarbeitung eskalieren — die Verarbeitung ist
            // nicht gescheitert, sondern bewusst angehalten. Der kontrollierte Abschluss bleibt
            // ausgenommen, weil er zuvor zugestellte Restverarbeitung auch während einer Pause
            // verbindlich beenden muss.
            if (candidateIds.Count > 0)
            {
                var now = DateTimeOffset.UtcNow;
                var pauseStates = await db.Projects.AsNoTracking()
                    .Where(x => candidateIds.Contains(x.Id))
                    .Select(x => new
                    {
                        x.Id,
                        x.OrchestrationPaused,
                        x.OrchestrationPausedUntilUtc,
                        Completing = x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing,
                    })
                    .ToListAsync(ct).ConfigureAwait(false);
                var activelyPausedIds = pauseStates
                    .Where(x => !x.Completing
                        && x.OrchestrationPaused
                        && (!x.OrchestrationPausedUntilUtc.HasValue || x.OrchestrationPausedUntilUtc.Value > now))
                    .Select(x => x.Id)
                    .ToHashSet();
                if (activelyPausedIds.Count > 0)
                    candidateIds = candidateIds.Where(x => !activelyPausedIds.Contains(x)).ToList();
            }
        }

        var entries = _hostRegistry.GetEntrySnapshots().ToDictionary(x => x.Key, x => x.Value);
        foreach (var projectId in candidateIds)
        {
            // Ein vererbter Watchdog-Abbruchzähler größer null ist ein eigenständiges
            // Unhealthy-Kriterium: Er wird erst durch einen erfolgreich quittierten fachlichen
            // Verarbeitungsschritt gelöscht. Dadurch zählt der permanente hang→abort→revive-
            // Zyklus (strukturell hängender Turn, dessen in-band-Timeout versagt) in jedem Takt
            // als betroffen — die gesunde Wiederbelebung ohne echten Verarbeitungsfortschritt
            // löscht die Zählung nicht mehr versehentlich.
            var unhealthy = !entries.TryGetValue(projectId, out var entry)
                || entry.RunTask.IsCompleted
                || entry.Host.LastUnhandledError is not null
                || entry.Host.WatchdogAbortCount > 0;
            if (!unhealthy)
            {
                _watchdogUnhealthyTicks.Remove(projectId);
                continue;
            }

            _watchdogUnhealthyTicks[projectId] = _watchdogUnhealthyTicks.GetValueOrDefault(projectId) + 1;
        }

        // Kandidaten, die aus dem durable Stand fallen (vollständig verarbeitet), verlieren
        // ihre Zählung sofort.
        foreach (var tracked in _watchdogUnhealthyTicks.Keys.ToArray())
        {
            if (!candidateIds.Contains(tracked))
                _watchdogUnhealthyTicks.Remove(tracked);
        }

        var escalated = _watchdogUnhealthyTicks
            .Where(x => x.Value >= HostContinuityEscalationTickThreshold)
            .Select(x => x.Key)
            .ToList();
        if (escalated.Count == 0)
        {
            _runtimeStatus?.ClearHostContinuity();
            return;
        }

        List<string> projectNames;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            projectNames = await db.Projects.AsNoTracking()
                .Where(x => escalated.Contains(x.Id))
                .OrderBy(x => x.Name)
                .Select(x => x.Name)
                .ToListAsync(ct).ConfigureAwait(false);
        }

        var projectPart = projectNames.Count == 0
            ? escalated.Count == 1 ? "ein Projekt" : escalated.Count + " Projekte"
            : escalated.Count == 1
                ? $"das Projekt „{projectNames[0]}“"
                : $"die Projekte „{string.Join("“, „", projectNames)}“";
        _runtimeStatus?.ReportHostContinuity(
            $"Die automatische Verarbeitung für {projectPart} ist seit mindestens fünf Minuten wiederholt fehlgeschlagen und derzeit unterbrochen. "
            + "Ihre Ereignisse sind sicher gespeichert und gehen nicht verloren; die Anwendung versucht weiterhin automatisch, die Verarbeitung fortzusetzen. "
            + "Prüfen Sie zuerst den Sessionfehler in der Projektdetailansicht dieses Projekts, danach das Auswahlfeld „Orchestrierungs-Plugin“ in diesem Bereich "
            + "und ob die zugehörige Copilot- oder Devin-Installation auf diesem Rechner vorhanden und startbar ist. "
            + "Soll das Projekt vorerst nicht verarbeitet werden, pausieren Sie es in der Orchestrierungs-Kachel der Projektdetailansicht. "
            + "Bleibt die Meldung bestehen, sichern Sie das Anwendungsprotokoll und wenden Sie sich an den Support.",
            DateTimeOffset.UtcNow);
    }

    /// <summary>Vollständiger idempotenter pending-Rescan aller Projekte: Jedes Projekt mit
    /// durablem pending Stand (nicht quittierte/pending SCM-Ereignisse oder nicht zugestellte
    /// Benutzer-Zwischenprompts) wird über den normalen Ingest-Pfad re-notifiziert. Der Rescan
    /// ist die Sicherheitsnetz-Invariante nach dem Pluginwechsel-Commit, im Fehlschlag-Rollback
    /// und einmalig nach der Session-Wiederherstellung: Auch ein im Übergangs- oder
    /// Neustartfenster eingegangenes Ereignis eines Projekts ohne Host wird spätestens hier
    /// wieder angestoßen — ohne App-Neustart und ohne neues Ereignis.</summary>
    /// <returns>Die Anzahl re-notifizierter Projekte.</returns>
    public async Task<int> RunPendingWorkRescanAsync(CancellationToken ct = default, IReadOnlySet<Guid>? excludedProjectIds = null, bool bypassPluginSwitch = false)
    {
        var invocation = Interlocked.Increment(ref _pendingWorkRescanInvocationCount);
        if (PendingWorkRescanFailureHook is { } failureHook)
            await failureHook(invocation, ct).ConfigureAwait(false);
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
            if (projectIds.Count > 0)
            {
                // Der projektbezogene Schalter gilt auch im Rescan vollständig: Projekte mit
                // deaktivierter smarter Orchestrierung werden für ereignisgetriebene Arbeit nicht
                // geweckt; ihr durable vorgehaltener Ereignisbestand bleibt erhalten und wird erst
                // nach der Reaktivierung fortgesetzt. Das Pausieren ist Normalzustand — kein
                // Ablehnungsereignis. Ausnahme konsistent zur Host-internen Zwischenprompt-Ausnahme:
                // Projekte mit vorgehaltenen/unterbrochenen Benutzer-Zwischenprompts (ausdrückliche
                // Anwenderaktionen) bleiben in der Menge, damit diese Prompts auch über einen
                // Anwendungsneustart hinweg zugestellt werden; die ereignisgetriebene Zustellung
                // bleibt host-seitig vollständig gesperrt.
                var userPromptProjectIds = withUserPrompts.ToHashSet();
                var disabledProjectIds = (await db.Projects.AsNoTracking()
                    .Where(x => !x.SmartOrchestrationEnabled)
                    .Select(x => x.Id)
                    .ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
                projectIds = projectIds.Where(x => !disabledProjectIds.Contains(x) || userPromptProjectIds.Contains(x)).ToList();
            }
        }

        if (excludedProjectIds is not null && excludedProjectIds.Count > 0)
            projectIds = projectIds.Where(x => !excludedProjectIds.Contains(x)).ToList();

        var resumed = 0;
        var failed = 0;
        foreach (var projectId in projectIds)
        {
            try
            {
                await ResumeProjectIngestAsync(projectId, ct, bypassPluginSwitch).ConfigureAwait(false);
                resumed++;
            }
            catch (Exception ex)
            {
                // Jedes Projekt wird best-effort versucht; ein Einzelprojekt-Fehler wird aber
                // niemals still verschluckt, sondern nach dem vollständigen Durchlauf aggregiert
                // als Misserfolg signalisiert, damit der begrenzte Recovery-Requeue erneut läuft.
                failed++;
                _logger.LogError(ex, "Der pending-Rescan-Wiederanstoß für Projekt {ProjektId} ist fehlgeschlagen; der durable Stand bleibt erhalten.", projectId);
            }
        }

        if (projectIds.Count > 0)
            _logger.LogInformation("Der idempotente pending-Rescan hat {Anzahl} Projekte mit durablem pending Stand erneut angestoßen.", resumed);
        if (failed > 0)
            throw new InvalidOperationException($"Der pending-Rescan-Wiederanstoß ist für {failed} von {projectIds.Count} Projekten fehlgeschlagen; der durable pending-Stand bleibt erhalten und wird über den Recovery-Requeue erneut angestoßen.");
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
    private async Task<string> TerminateHostForPluginSwitchAsync(Guid projectId, ProjectOrchestrationHostEntry entry, CancellationToken ct)
    {
        var host = entry.Host;
        try
        {
            var termination = host.TerminateForPluginSwitchAsync(CancellationToken.None);
            var controlled = await Task.WhenAny(termination, Task.Delay(_hostSwitchTerminationTimeout, ct)).ConfigureAwait(false);
            if (controlled == termination)
            {
                await termination.ConfigureAwait(false);
                return host.PluginSwitchTeardownEvidence?.IsReliable == true
                    ? "controlled"
                    : "error:unverified-teardown";
            }

            // Erzwungene Beendigung nach dem hostbezogenen Budget: Prozessbaumende über die
            // Entsorgung (Tokenwiderruf inklusive) und kurze Nachfrist auf das Schleifenende.
            // Auch dieser Ausgang gilt nur mit nachgewiesenem Prozessbaumende und Tokenwiderruf.
            // Die Entsorgung selbst ist hart begrenzt: Ein hängender Teardown (z. B. blockierte
            // Datenbankarbeit im Tokenwiderruf) darf das Gesamtbudget niemals unbegrenzt offen
            // halten — bei Überschreitung gilt der Host als nicht aufgelöst und wird quarantäniert.
            await DisposeHostBoundedAsync(host, ForcedDisposeBudget).ConfigureAwait(false);
            var grace = await Task.WhenAny(entry.RunTask, Task.Delay(TimeSpan.FromSeconds(5), ct)).ConfigureAwait(false);
            return grace == entry.RunTask && host.PluginSwitchTeardownEvidence?.IsReliable == true
                ? "timeout-kill"
                : "timeout-unresolved";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Gesamtbudget oder Aufruferabbruch: Die kontrollierte Wartezeit ist erschöpft; die
            // erzwungene Beendigung wird noch versucht, der Host gilt aber als nicht nachweisbar
            // kontrolliert beendet. Auch dieser Restpfad ist hart begrenzt, damit die
            // Beendigungsaufgabe selbst garantiert endet.
            await DisposeHostBoundedAsync(host, ForcedDisposeBudget).ConfigureAwait(false);
            return "timeout-unresolved";
        }
        catch (Exception ex)
        {
            return "error:" + ex.GetType().Name;
        }
    }

    /// <summary>Harte Obergrenze der erzwungenen Host-Entsorgung im Pluginwechsel. Die internen
    /// Teardown-Teilstrecken des Hosts besitzen eigene engere Timeouts; diese Kappe ist die
    /// defense-in-depth-Grenze des Gesamtaufrufs, damit kein hängender Einzelteardown das
    /// Pluginwechsel-Gesamtbudget unbegrenzt offen halten kann.</summary>
    private static readonly TimeSpan ForcedDisposeBudget = TimeSpan.FromSeconds(15);

    /// <summary>Entsorgt einen Host hart begrenzt: Kehrt die Entsorgung nicht innerhalb des
    /// Budgets zurück, wird sie im Hintergrund weiterlaufen gelassen, aber zuverlässig beobachtet
    /// (kein unobserved exception) — der Aufrufer behandelt den Host dann als nicht nachweisbar
    /// beendet, was den Quarantäne- und Rollback-Pfad auslöst, statt unbegrenzt zu hängen.</summary>
    private static async Task DisposeHostBoundedAsync(ProjectOrchestrationSessionHost host, TimeSpan budget)
    {
        Task disposeTask;
        try
        {
            disposeTask = host.DisposeAsync().AsTask();
        }
        catch (Exception)
        {
            return;
        }

        var completed = await Task.WhenAny(disposeTask, Task.Delay(budget)).ConfigureAwait(false);
        if (completed == disposeTask)
        {
            try { await disposeTask.ConfigureAwait(false); }
            catch (Exception) { }
            return;
        }

        // Der überzogene Hintergrundteardown wird zuverlässig beobachtet, damit weder ein
        // unobserved exception entsteht noch der begrenzte Pfad auf ihn wartet.
        _ = disposeTask.ContinueWith(
            static (faulted, _) => { _ = faulted.Exception; },
            null,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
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

                // Der projektbezogene Schalter gilt auch über einen Anwendungsneustart hinweg:
                // Projekte mit deaktivierter smarter Orchestrierung werden für ereignisgetriebene
                // Arbeit nicht wiederhergestellt — weder über ihre persistierte Session noch über
                // durable vorgehaltene Ereignisse. Ihr Bestand bleibt durable erhalten und wird erst
                // nach der Reaktivierung fortgesetzt. Projekte im kontrollierten Abschluss bleiben
                // ausgenommen, weil dieser Übergang ein globaler Teardown und keine Orchestrierung
                // ist. Ebenso ausgenommen sind Projekte mit vorgehaltenen/unterbrochenen
                // Benutzer-Zwischenprompts (ausdrückliche Anwenderaktionen, konsistent zur
                // Host-internen Zwischenprompt-Ausnahme): Sie werden wiederhergestellt, damit der
                // Prompt zugestellt werden kann — die ereignisgetriebene Zustellung bleibt dabei
                // host-seitig vollständig gesperrt.
                var userPromptProjectIds = withUserPrompts.ToHashSet();
                var disabledProjectIds = (await db.Projects.AsNoTracking()
                    .Where(x => !x.SmartOrchestrationEnabled)
                    .Select(x => x.Id)
                    .ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
                projectIds = projectIds
                    .Where(x => completingProjectIds.Contains(x) || !disabledProjectIds.Contains(x) || userPromptProjectIds.Contains(x))
                    .ToList();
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
            if (host is null)
            {
                _logger.LogInformation("Die Wiederherstellung der Orchestrierungs-Session für Projekt {ProjektId} wird während eines Pluginwechsels verschoben; es entsteht kein Host außerhalb der Übergangskontrolle.", projectId);
                continue;
            }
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
            try
            {
                await RunPendingWorkRescanAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Einzelprojekt-Fehler des Neustart-Rescans dürfen die Wiederherstellung der
                // übrigen Sessions nicht blockieren; der durable Stand bleibt erhalten und wird
                // über denselben begrenzten Recovery-Requeue wie nach dem Pluginwechsel erneut
                // angestoßen statt bis zum nächsten externen Ereignis liegen zu bleiben.
                _logger.LogError(ex, "Der pending-Rescan nach dem Anwendungsneustart ist für einzelne Projekte fehlgeschlagen; der Wiederanstoß wird kontrolliert erneut geplant.");
                _recoverySupervisor.SchedulePendingWorkRecoveryRequeue("Anwendungsneustart");
            }
        }
    }

    /// <summary>Erzeugt den projektbezogenen Host für die flüchtige Registry. Die Registry selbst
    /// serialisiert Erzeugung und Lebenszyklus; diese Fabrik kapselt lediglich die Abhängigkeiten
    /// und den projektbezogenen Sessionroot.</summary>
    private ProjectOrchestrationSessionHost CreateHost(Guid projectId)
    {
        var sessionRoot = Path.Combine(_sessionRootBase, projectId.ToString("N"));
        return new ProjectOrchestrationSessionHost(
            projectId,
            _scopeFactory,
            _backendFactory,
            _mcpServer,
            sessionRoot,
            _loggerFactory.CreateLogger<ProjectOrchestrationSessionHost>(),
            _hostIdleWaitInterval,
            _sessionDisposeTimeout,
            _tokenRevocationTimeout,
            _turnTimeout,
            _hostCleanupFailureHook,
            HostMinimumErrorBackoffOverride,
            _eventBatchCollectionWindow);
    }

    /// <summary>Dünner fachlicher Übergabepunkt an die Host-Registry. Der verwendete Sperr-
    /// und Quarantänemechanismus bleibt ausschließlich dort bzw. im Pluginwechsel-Koordinator.</summary>
    private ProjectOrchestrationSessionHost? EnsureHost(Guid projectId, bool allowDuringPluginSwitch = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _hostRegistry.EnsureHost(projectId, allowDuringPluginSwitch);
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

    /// <summary>Harte Obergrenze der Einzel-Host-Entsorgung beim Anwendungsshutdown. Wie im
    /// Pluginwechsel darf ein hängender Host-Teardown (z. B. eine Cancellation nicht kooperativ
    /// beachtende Datenbankoperation im Tokenwiderruf) den Shutdown niemals unbegrenzt offen halten.</summary>
    private static readonly TimeSpan ShutdownPerHostDisposeBudget = TimeSpan.FromSeconds(15);

    /// <summary>Hartes Gesamtbudget der gesamten Manager-Entsorgung beim Anwendungsshutdown.
    /// Die Hosts werden parallel entsorgt; dennoch darf die Gesamtdauer nicht von der
    /// Projektanzahl oder einem einzelnen blockierten Pfad abhängen — nach Ablauf kehrt die
    /// Entsorgung verbindlich zurück, überzogene Restarbeiten werden zuverlässig beobachtet.</summary>
    private static readonly TimeSpan ShutdownTotalDisposeBudget = TimeSpan.FromSeconds(30);

    /// <summary>Beendet alle Hosts kontrolliert (Token-Widerruf, Prozessende). Die Entsorgung ist
    /// global begrenzt: Die Hosts werden parallel statt sequenziell abgearbeitet, jede Einzel-
    /// Entsorgung ist zusätzlich hart per Zeitkappe begrenzt und das Warten auf den Gesamtabschluss
    /// besitzt ein eigenes hartes Budget — der Anwendungsshutdown hängt damit niemals unbegrenzt
    /// an einer einzelnen blockierten Host- oder Datenbankoperation.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try { _lifetimeCancellation.Cancel(); }
        catch (Exception) { }

        if (_watchdogTask is not null)
        {
            // Der Watchdog darf nicht parallel zur weiteren Container-Auflösung weiter Datenbank-
            // Scopes erzeugen. Er besitzt eine eigene Fehlerkapselung und wird daher nach dem
            // Abbruch mit kleinem Budget abgeschlossen; ein pathologisch überzogener Restlauf wird
            // beobachtet statt unbeobachtet im Hintergrund zu verbleiben.
            var watchdogCompleted = await Task.WhenAny(_watchdogTask, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
            if (watchdogCompleted == _watchdogTask)
            {
                try { await _watchdogTask.ConfigureAwait(false); }
                catch (Exception) { }
            }
            else
            {
                _ = _watchdogTask.ContinueWith(
                    static (faulted, _) => { _ = faulted.Exception; },
                    null,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        List<ProjectOrchestrationHostEntry> entries;
        lock (Sync)
        {
            entries = _hostRegistry.DrainAll();
            entries.AddRange(_pluginSwitch.DrainQuarantinedEntries());
        }

        _hostRegistry.CancelRun();

        var disposals = entries
            .Select(entry => DisposeHostAtShutdownAsync(entry))
            .ToArray();
        try
        {
            // Defense-in-depth: Das Warten auf alle parallel laufenden Host-Entsorgungen ist selbst
            // hart begrenzt. Überzogene Restarbeiten laufen im Hintergrund zu Ende und werden
            // zuverlässig beobachtet (kein unobserved exception) — der Shutdown kehrt dennoch
            // verbindlich innerhalb des Gesamtbudgets zurück.
            var whenAll = Task.WhenAll(disposals);
            var completed = await Task.WhenAny(whenAll, Task.Delay(_shutdownTotalDisposeBudget)).ConfigureAwait(false);
            if (completed == whenAll)
                await whenAll.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Beim Shutdown ist die Entsorgung best effort; Einzelfehler sind bereits je Host
            // abgefangen — dieser Catch ist lediglich die letzte Absicherung des Gesamtpfads.
        }

        _hostRegistry.DisposeRun();
        try { _lifetimeCancellation.Dispose(); }
        catch (Exception) { }
    }

    /// <summary>Entsorgt einen einzelnen Host beim Anwendungsshutdown hart begrenzt: zunächst
    /// kurze Nachfrist auf das Schleifenende, danach die Host-Entsorgung unter einer eigenen
    /// harten Zeitkappe. Kehrt die Entsorgung nicht rechtzeitig zurück, läuft sie beobachtet im
    /// Hintergrund weiter, statt den Shutdown zu blockieren.</summary>
    private async Task DisposeHostAtShutdownAsync(ProjectOrchestrationHostEntry entry)
    {
        try
        {
            await entry.RunTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Der kontrollierte Abbruch ist best effort; das Token wird in jedem Fall widerrufen.
        }

        await DisposeHostBoundedAsync(entry.Host, _shutdownPerHostDisposeBudget).ConfigureAwait(false);
    }
}
