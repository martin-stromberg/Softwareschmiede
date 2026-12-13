using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
    private readonly IOrchestrationAgentBackend _backend;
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
    /// <param name="backend">Das Orchestrierungs-Agenten-Backend (produktiv Copilot, in Tests gefälscht).</param>
    /// <param name="loggerFactory">Loggerfabrik für die Hosts.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="sessionRootBase">Wurzelverzeichnis der geschützten Sessionverzeichnisse;
    /// <see langword="null"/> nutzt den Standardpfad im lokalen Anwendungsdatenverzeichnis.</param>
    public ProjectOrchestrationSessionManager(
        IServiceScopeFactory scopeFactory,
        IOrchestrationMcpServer mcpServer,
        IOrchestrationAgentBackend backend,
        ILoggerFactory loggerFactory,
        ILogger<ProjectOrchestrationSessionManager> logger,
        string? sessionRootBase = null,
        TimeSpan? hostIdleWaitInterval = null)
    {
        _scopeFactory = scopeFactory;
        _mcpServer = mcpServer;
        _backend = backend;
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

    /// <summary>Prüft, ob die interne Aktivierung des smarten Orchestrierungspfads gesetzt ist.</summary>
    public async Task<bool> IsEnabledAsync(CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<AppSettingService>();
        return await settings.GetSmartOrchestrationInternalEnabledAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Meldet die durable Aufnahme eines smarten Ereignisses: stellt sicher, dass genau
    /// ein Host für das Projekt existiert, und weckt dessen Zustellschleife.</summary>
    public async Task NotifyEventIngestedAsync(Guid projectId, CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        var host = EnsureHost(projectId);
        host.NotifyEventsAvailable();
    }

    /// <summary>Stellt nach einem Anwendungsneustart die zuvor aktiven Sessions wieder her:
    /// Alle Projekte mit persistierter SessionId oder vorgehaltenen/nicht abgeschlossenen
    /// Ereignissen erhalten einen Host, der die vorherige Session lädt und den Neustart als
    /// Initialprompt mit der Aufforderung zur Fortsetzung erhält. Unverarbeitete Ereignisse
    /// bleiben durable erhalten; nicht abgeschlossene Zustellungen werden im Host wieder
    /// vorgehalten statt verloren zu gehen.</summary>
    public async Task RestoreSessionsAsync(CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(ct).ConfigureAwait(false))
        {
            _logger.LogDebug("Die interne smarte Orchestrierung ist nicht aktiviert; keine Session-Wiederherstellung.");
            return;
        }

        List<Guid> projectIds;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            projectIds = await db.Projects.AsNoTracking()
                .Where(x => x.OrchestrationSessionId != null)
                .Select(x => x.Id)
                .ToListAsync(ct).ConfigureAwait(false);
            var withEvents = await db.ProjectOrchestrationEvents.AsNoTracking()
                .Where(x => x.Status == Domain.Enums.ProjectOrchestrationEventStatus.Pending
                            || x.Status == Domain.Enums.ProjectOrchestrationEventStatus.Delivered
                            || x.Status == Domain.Enums.ProjectOrchestrationEventStatus.Processing)
                .Select(x => x.ProjectId)
                .Distinct()
                .ToListAsync(ct).ConfigureAwait(false);
            projectIds = projectIds.Union(withEvents).Distinct().ToList();
        }

        foreach (var projectId in projectIds)
        {
            var host = EnsureHost(projectId);
            host.NotifyEventsAvailable();
        }

        if (projectIds.Count > 0)
        {
            _logger.LogInformation("{Anzahl} Orchestrierungs-Sessions werden nach dem Anwendungsneustart wiederhergestellt.", projectIds.Count);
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
                _backend,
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
