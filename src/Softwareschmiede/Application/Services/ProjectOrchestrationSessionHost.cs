using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Die langlebige Orchestrierungs-Session genau eines Projekts. Der Host startet den
/// isolierten Agentenprozess auf dem Copilot-ACP-Fundament, etabliert den Systemprompt primär
/// über das Agent-Profil und zusätzlich als Verstärkungsabschnitt im Initialprompt, stellt
/// vorgehaltene Ereignisse sequenziert und batchweise als je einen gemeinsamen Prompt zu
/// (höchstens 32 Ereignisse und 1 MiB normalisiertes JSON je Batch) und kehrt dabei erst mit
/// dem quittierten Prompt-Frame am Turn-Ende zurück — laufende Turns werden niemals unbestimmt
/// unterbrochen. Bei Kommunikationsfehlern wird die Session kontrolliert neu gestartet (neues
/// Token, <c>session/load</c> mit der persistierten Id); nicht ladbare Sessions führen zum
/// kontrollierten Neuaufbau mit Wiederherstellung des Verarbeitungsstands über die Schnittstelle.
/// Ereignisse gehen dabei niemals verloren: der durable projektbezogene Speicher ist führend;
/// nicht quittierte oder ungeklärte Zustellungen werden wieder vorgehalten und mit
/// Recovery-Hinweis erneut zugestellt. Die projektbezogene Pause unterbindet neue Zustellungen,
/// ohne laufende Verarbeitung zu zerstören. Nicht behandelbare Fehler werden als sichtbar
/// offene Dauerfehler protokolliert und im Audit festgehalten — es gibt keinen automatischen
/// Fallback in den klassischen Modus.</summary>
public sealed class ProjectOrchestrationSessionHost : IAsyncDisposable
{
    private static readonly TimeSpan IdleWaitInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan MinimumBackoff = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaximumBackoff = TimeSpan.FromMinutes(5);

    private readonly Guid _projectId;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOrchestrationAgentBackend _backend;
    private readonly IOrchestrationMcpServer _mcpServer;
    private readonly string _sessionRootPath;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);

    private readonly TimeSpan _idleWaitInterval;
    private IOrchestrationAgentSession? _session;
    private string? _sessionKey;
    private int _consecutiveFailures;
    private long _recoveryHintUpToSequence;
    private volatile bool _controlledCompletionRequested;
    private bool _disposed;

    /// <summary>Erstellt den Host eines Projekts.</summary>
    public ProjectOrchestrationSessionHost(
        Guid projectId,
        IServiceScopeFactory scopeFactory,
        IOrchestrationAgentBackend backend,
        IOrchestrationMcpServer mcpServer,
        string sessionRootPath,
        ILogger logger,
        TimeSpan? idleWaitInterval = null)
    {
        _projectId = projectId;
        _scopeFactory = scopeFactory;
        _backend = backend;
        _mcpServer = mcpServer;
        _sessionRootPath = sessionRootPath;
        _logger = logger;
        _idleWaitInterval = idleWaitInterval ?? IdleWaitInterval;
    }

    /// <summary>Die aktuelle ACP-SessionId des laufenden Agenten (diagnostisch).</summary>
    public string? CurrentSessionId => _session?.SessionId;

    /// <summary>Weckt die Zustellschleife nicht blockierend (z. B. nach einer Ereignisaufnahme).</summary>
    public void NotifyEventsAvailable()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Ein bereits geweckter Host muss nicht erneut geweckt werden.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Leitet den kontrollierten Abschluss ein. Ein bereits laufender Turn wird nicht
    /// abgebrochen; nach seiner Rückkehr werden keine neuen, niemals zugestellten Ereignisse mehr
    /// gebündelt. Die Methode ist idempotent und nicht blockierend.</summary>
    public void BeginControlledCompletion()
    {
        _controlledCompletionRequested = true;
        NotifyEventsAvailable();
    }

    /// <summary>Ob dieser Host im kontrollierten Abschluss ist (diagnostisch/testbar).</summary>
    public bool IsControlledCompletionRequested => _controlledCompletionRequested;

    /// <summary>Die langlaufende Zustellschleife des Hosts. Sie endet mit dem Abbruchtoken
    /// (Anwendungsende) oder nach kontrolliertem Abschluss des Moduswechsels.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await DeliverPendingEventsAsync(ct).ConfigureAwait(false);
                    _consecutiveFailures = 0;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Jeder Fehler des Session-/Zustellpfads führt zum kontrollierten Neustart:
                    // Die Session wird entsorgt und beim nächsten Durchlauf mit neuem Token und
                    // session/load der persistierten Id wieder aufgebaut. Auch im kontrollierten
                    // Abschluss gilt das für bereits zugestellte Recovery-Ereignisse; neue Pending-
                    // Ereignisse bleiben dabei ausgeschlossen. Nicht behandelbare Dauerfehler bleiben
                    // sichtbar offen (Log + Audit), ein Fallback in den klassischen Modus existiert nicht.
                    _consecutiveFailures++;
                    _logger.LogError(ex, "Orchestrierungs-Session für Projekt {ProjektId} fehlgeschlagen (Versuch {Versuch}); kontrollierter Neustart folgt.", _projectId, _consecutiveFailures);
                    await TeardownSessionAsync().ConfigureAwait(false);
                    await RecordLifecycleAuditAsync("session-error", ex.GetType().Name, null).ConfigureAwait(false);
                    var backoff = TimeSpan.FromTicks(Math.Min(MinimumBackoff.Ticks * (1L << Math.Min(_consecutiveFailures - 1, 6)), MaximumBackoff.Ticks));
                    try
                    {
                        await Task.Delay(backoff, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    continue;
                }

                if (_controlledCompletionRequested)
                {
                    break;
                }

                try
                {
                    // Neben der ereignisgetriebenen Weckung prüft die Schleife periodisch Pausenende
                    // und neu vorgehaltene Ereignisse (z. B. nach App-Neustart ohne Notify).
                    await _wake.WaitAsync(_idleWaitInterval, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            if (_controlledCompletionRequested)
            {
                await TeardownSessionAsync().ConfigureAwait(false);
                await CompleteControlledCompletionAsync().ConfigureAwait(false);
                await RecordLifecycleAuditAsync("session-controlled-completion", null, null).ConfigureAwait(false);
            }
        }
    }

    private async Task DeliverPendingEventsAsync(CancellationToken ct)
    {
        // Vor jeder Sessionbeschaffung den persistenten Übergang prüfen. Wenn der kontrollierte
        // Abschluss bereits eingeleitet ist und keine früher zugestellte Verarbeitung mehr offen
        // ist, darf keine neue Agentensession nur zum sofortigen Beenden gestartet werden.
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var completing = await db.Projects.AsNoTracking()
                .Where(x => x.Id == _projectId)
                .Select(x => x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (completing)
            {
                _controlledCompletionRequested = true;
                var hasInflightWork = await db.ProjectOrchestrationEvents.AsNoTracking()
                    .AnyAsync(x => x.ProjectId == _projectId
                        && (x.Status == ProjectOrchestrationEventStatus.Delivered
                            || x.Status == ProjectOrchestrationEventStatus.Processing
                            || (x.Status == ProjectOrchestrationEventStatus.Pending
                                && x.ProcessingError == ProjectOrchestrationEventStore.RedeliveryUncertaintyMarker)), ct).ConfigureAwait(false);
                if (_session is null && !hasInflightWork)
                {
                    return;
                }
            }
        }

        await EnsureSessionAsync(ct).ConfigureAwait(false);
        while (!ct.IsCancellationRequested)
        {
            bool paused;
            bool completing;
            Guid? batchId;
            IReadOnlyList<ProjectOrchestrationEvent> events;
            using (var scope = _scopeFactory.CreateScope())
            {
                var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                completing = await projectService.GetTransitionStateAsync(_projectId, ct).ConfigureAwait(false) == ProjectOrchestrationTransitionState.Completing;
                if (completing)
                    _controlledCompletionRequested = true;
                paused = await projectService.IsPausedAsync(_projectId, ct).ConfigureAwait(false);
                if (paused && !completing)
                {
                    // Die Pause unterbindet neue Orchestrierungsschritte. In Verarbeitung
                    // befindliches ist hier bereits abgeschlossen, weil die Schleife streng
                    // sequenziell arbeitet; vorgehaltene und neue Ereignisse bleiben durable
                    // gespeichert und werden nach dem Pausenende gebündelt zugestellt.
                    break;
                }

                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                (batchId, events) = await store.CreateDeliveryBatchAsync(
                    _projectId,
                    ProjectOrchestrationEventStore.MaximumBatchEvents,
                    ProjectOrchestrationEventStore.MaximumBatchNormalizedPayloadUtf8Bytes,
                    ct,
                    recoveryOnly: completing).ConfigureAwait(false);
            }

            if (batchId is null)
            {
                break;
            }

            await DeliverBatchAsync(batchId.Value, events, ct).ConfigureAwait(false);
        }
    }

    private async Task DeliverBatchAsync(Guid batchId, IReadOnlyList<ProjectOrchestrationEvent> events, CancellationToken ct)
    {
        var session = _session ?? throw new InvalidOperationException("Die Orchestrierungs-Session ist nicht gestartet.");
        var sessionKey = _sessionKey ?? throw new InvalidOperationException("Die Orchestrierungs-Session hat keinen Sessionkey.");
        // Recovery-Hinweis: durable Markierung am Ereignis (überlebt App-Neustarts) oder die
        // sitzungsinterne Sequenzmarke desselben Hosts. Damit trägt jede Wiederzustellung mit
        // ungeklärtem Verarbeitungsstand den verbindlichen Hinweis auf mögliche Teilbarbeitung.
        var recoveryHint = events.Any(x => x.ProcessingError is not null || x.LocalSequence <= _recoveryHintUpToSequence);
        var prompt = OrchestrationPromptComposer.BuildBatchPrompt(events, recoveryHint);
        _mcpServer.OpenDeliveryBatch(sessionKey, batchId);
        try
        {
            // Die Batchbildung hat die Ereignisse bereits als zugestellt markiert. Erst der
            // quittierte Prompt-Frame (Antwort am Turn-Ende) lässt diesen Zustand bestehen:
            // schlägt die Zustellung fehl oder bleibt die Quittierung aus, werden die Ereignisse
            // wieder vorgehalten — „zugestellt" ist damit eindeutig der quittierte Frame.
            await session.SendPromptAndWaitTurnEndAsync(prompt, ct).ConfigureAwait(false);
            using (var scope = _scopeFactory.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                await store.MarkBatchProcessingAsync(batchId, CancellationToken.None).ConfigureAwait(false);
                await store.CompleteBatchAsync(batchId, processingError: null, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Nicht quittierte Zustellung: Der Batch wird wieder vorgehalten (der Agent hat die
            // Ereignisse möglicherweise nie gesehen) und der Fehler dem kontrollierten Neustart
            // der äußeren Schleife übergeben. Die Wiederzustellung erhält den Recovery-Hinweis,
            // weil der Verarbeitungsstand ungeklärt ist.
            using (var scope = _scopeFactory.CreateScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                await store.ResetBatchToPendingAsync(batchId, CancellationToken.None).ConfigureAwait(false);
            }

            _recoveryHintUpToSequence = Math.Max(_recoveryHintUpToSequence, events[^1].LocalSequence);
            throw;
        }
        finally
        {
            _mcpServer.CloseDeliveryBatch(sessionKey, batchId);
        }
    }

    private async Task EnsureSessionAsync(CancellationToken ct)
    {
        if (_session is not null)
        {
            return;
        }

        string? persistedSessionId;
        string globalPrompt;
        string projectPrompt;
        using (var scope = _scopeFactory.CreateScope())
        {
            var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            var promptService = scope.ServiceProvider.GetRequiredService<OrchestrationPromptService>();
            persistedSessionId = await projectService.GetSessionIdAsync(_projectId, ct).ConfigureAwait(false);
            globalPrompt = await promptService.GetAsync(ct).ConfigureAwait(false);
            projectPrompt = await projectService.GetOrchestrationPromptAsync(_projectId, ct).ConfigureAwait(false);
        }

        var sessionKey = Guid.NewGuid().ToString("N");
        var launch = new OrchestrationAgentProcessLaunch(
            _projectId,
            OrchestrationPromptComposer.BuildSystemPrompt(),
            sessionKey,
            _sessionRootPath);
        var session = await _backend.StartAsync(launch, ct).ConfigureAwait(false);

        var restarted = false;
        var rebuilt = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(persistedSessionId))
            {
                try
                {
                    await session.LoadSessionAsync(persistedSessionId, ct).ConfigureAwait(false);
                    restarted = true;
                    await RecordLifecycleAuditAsync("session-loaded", null, persistedSessionId).ConfigureAwait(false);
                    _logger.LogInformation("Orchestrierungs-Session {SessionId} für Projekt {ProjektId} geladen.", persistedSessionId, _projectId);
                }
                catch (OrchestrationSessionLoadException ex)
                {
                    // Kontrollierter Neuaufbau: kein blindes Vertrauen in session/load — der
                    // Verarbeitungsstand wird über den durable projektbezogenen Speicher und
                    // die Schnittstelle wiederhergestellt. Derselbe Mechanismus gilt für
                    // CLI-Update, geändertes COPILOT_HOME, Absturz und unzustellbare Sessions.
                    _logger.LogWarning(ex, "Die persistierte Orchestrierungs-Session {SessionId} für Projekt {ProjektId} ist nicht ladbar; kontrollierter Neuaufbau.", persistedSessionId, _projectId);
                    rebuilt = true;
                }
            }

            if (rebuilt || string.IsNullOrWhiteSpace(persistedSessionId))
            {
                var newSessionId = await session.StartNewSessionAsync(ct).ConfigureAwait(false);
                using (var scope = _scopeFactory.CreateScope())
                {
                    var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                    await projectService.SetSessionIdAsync(_projectId, newSessionId, CancellationToken.None).ConfigureAwait(false);
                }

                await RecordLifecycleAuditAsync(rebuilt ? "session-rebuilt" : "session-started", null, newSessionId).ConfigureAwait(false);
                _logger.LogInformation("Neue Orchestrierungs-Session {SessionId} für Projekt {ProjektId} gestartet (Neuaufbau: {Neuaufbau}).", newSessionId, _projectId, rebuilt);
            }

            if (restarted || rebuilt)
            {
                // Nach jedem Neustart werden nicht abgeschlossene Ereignisse wieder vorgehalten.
                // Bereits abgeschlossene bleiben unberührt und werden niemals erneut zugestellt;
                // die Wiederzustellung erfolgt mit Recovery-Hinweis bis zur Sequenzmarke.
                using var scope = _scopeFactory.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
                var watermark = await store.GetCurrentSequenceAsync(_projectId, ct).ConfigureAwait(false);
                var reset = await store.ResetUnfinishedToPendingAsync(_projectId, ct).ConfigureAwait(false);
                if (reset > 0)
                {
                    _recoveryHintUpToSequence = Math.Max(_recoveryHintUpToSequence, watermark);
                    _logger.LogInformation("{Anzahl} nicht abgeschlossene Orchestrierungsereignisse für Projekt {ProjektId} wurden nach dem Neustart wieder vorgehalten.", reset, _projectId);
                }
            }

            // Der Initialprompt trägt den Steuerungskern als klar markierten Verstärkungsabschnitt
            // sowie die Neustart-Meldung mit der Aufforderung, vorherige Arbeiten fortzusetzen.
            var initialPrompt = OrchestrationPromptComposer.BuildInitialPrompt(restart: restarted && !rebuilt, rebuilt, globalPrompt, projectPrompt);
            await session.SendPromptAndWaitTurnEndAsync(initialPrompt, ct).ConfigureAwait(false);
        }
        catch
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception) { }
            try { await _mcpServer.EndSessionAsync(_projectId, sessionKey, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception) { }
            throw;
        }

        _session = session;
        _sessionKey = sessionKey;
    }

    /// <summary>Schließt den persistenten Übergang nach dem kontrollierten Beenden ab. Die alte
    /// Session-Id wird verworfen, weil die Agentensession beendet ist; nicht zugestellte durable
    /// Ereignisse bleiben unangetastet vorgehalten.</summary>
    private async Task CompleteControlledCompletionAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = await db.Projects.FindAsync([_projectId], CancellationToken.None).ConfigureAwait(false);
            if (project is null)
                return;
            if (project.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
                project.OrchestrationTransitionState = ProjectOrchestrationTransitionState.None;
            project.OrchestrationSessionId = null;
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation("Kontrollierter Orchestrierungsabschluss für Projekt {ProjektId} abgeschlossen.", _projectId);
        }
        catch (Exception ex)
        {
            // Der Übergang darf nicht unklar enden: Der offene Zustand bleibt persistent erhalten
            // und wird beim nächsten Start erneut behandelt; der Fehler ist im Log sichtbar.
            _logger.LogError(ex, "Der kontrollierte Orchestrierungsabschluss für Projekt {ProjektId} konnte nicht persistent abgeschlossen werden.", _projectId);
        }
    }

    private async Task TeardownSessionAsync()
    {
        var session = _session;
        var sessionKey = _sessionKey;
        _session = null;
        _sessionKey = null;
        if (session is not null)
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Fehler beim Entsorgen der Orchestrierungs-Session für Projekt {ProjektId}.", _projectId); }
        }

        if (sessionKey is not null)
        {
            try { await _mcpServer.EndSessionAsync(_projectId, sessionKey, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Der MCP-Sessionzugang für Projekt {ProjektId} konnte nicht widerrufen werden.", _projectId); }
        }
    }

    private async Task RecordLifecycleAuditAsync(string outcome, string? error, string? acpSessionId)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var canonical = await db.GitRepositories.AsNoTracking()
                .Where(x => x.ProjectId == _projectId && x.Active)
                .Select(x => x.CanonicalAddress ?? x.RepositoryUrl)
                .FirstOrDefaultAsync() ?? "unbekannt";
            var audit = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationAuditService>();
            await audit.RecordAsync(new ProjectOrchestrationAuditEntry
            {
                ProjectId = _projectId,
                CanonicalRepositoryAddress = canonical,
                SessionId = acpSessionId ?? _sessionKey,
                ToolName = "orchestration_session",
                Outcome = error is null ? outcome : outcome + ":" + error,
                CorrelationId = Guid.NewGuid().ToString("N"),
            }, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Das Audit ist nachvollziehbare Pflicht, darf aber die Recovery nicht verklemmen.
            _logger.LogWarning(ex, "Der Session-Lebenszyklus-Auditeintrag für Projekt {ProjektId} konnte nicht geschrieben werden.", _projectId);
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await TeardownSessionAsync().ConfigureAwait(false);
        try { _wake.Dispose(); }
        catch (Exception) { }
    }
}
