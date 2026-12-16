using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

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
    private readonly string _sessionRootBase;
    private readonly TimeSpan? _hostIdleWaitInterval;
    private readonly object _sync = new();
    private readonly Dictionary<Guid, HostEntry> _hosts = [];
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
    public ProjectOrchestrationSessionManager(
        IServiceScopeFactory scopeFactory,
        IOrchestrationMcpServer mcpServer,
        IOrchestrationAgentBackendFactory backendFactory,
        ILoggerFactory loggerFactory,
        ILogger<ProjectOrchestrationSessionManager> logger,
        string? sessionRootBase = null,
        TimeSpan? hostIdleWaitInterval = null)
    {
        _scopeFactory = scopeFactory;
        _mcpServer = mcpServer;
        _backendFactory = backendFactory;
        _loggerFactory = loggerFactory;
        _logger = logger;
        _hostIdleWaitInterval = hostIdleWaitInterval;
        _sessionRootBase = sessionRootBase ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Softwareschmiede", "orchestration-sessions");
    }

    /// <summary>Die Anzahl aktuell laufender Hosts (diagnostisch/testbar).</summary>
    public int ActiveHostCount
    {
        get { lock (_sync) return _hosts.Count; }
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

        var host = EnsureHost(projectId);
        host.NotifyEventsAvailable();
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
