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
    private readonly IOrchestrationAgentBackendFactory _backendFactory;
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
    private volatile bool _pluginSwitchTerminationRequested;
    private int _pluginSwitchResetDone;
    private volatile CancellationTokenSource? _loopCancellation;
    private readonly TaskCompletionSource _loopEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string _currentActivity = "Wird initialisiert";
    private volatile string? _lastUnhandledError;
    private volatile string? _userToolingInventorySummary;
    private volatile string? _activePluginId;
    private volatile string? _boundSessionPluginId;
    private volatile bool _hasActiveAgentSession;
    private bool _disposed;

    /// <summary>Erstellt den Host eines Projekts.</summary>
    public ProjectOrchestrationSessionHost(
        Guid projectId,
        IServiceScopeFactory scopeFactory,
        IOrchestrationAgentBackendFactory backendFactory,
        IOrchestrationMcpServer mcpServer,
        string sessionRootPath,
        ILogger logger,
        TimeSpan? idleWaitInterval = null)
    {
        _projectId = projectId;
        _scopeFactory = scopeFactory;
        _backendFactory = backendFactory;
        _mcpServer = mcpServer;
        _sessionRootPath = sessionRootPath;
        _logger = logger;
        _idleWaitInterval = idleWaitInterval ?? IdleWaitInterval;
    }

    /// <summary>Die aktuelle ACP-SessionId des laufenden Agenten (diagnostisch).</summary>
    public string? CurrentSessionId => _session?.SessionId;

    /// <summary>Endanwender-verständliche aktuelle Aktivität des Hosts (thread-sicher gelesen).</summary>
    public string CurrentActivity => _currentActivity;

    /// <summary>Letzter nicht behandelter, weiterhin offener Dauerfehler des Hosts; <see langword="null"/> im fehlerfreien Lauf.</summary>
    public string? LastUnhandledError => _lastUnhandledError;

    /// <summary>Anzahl aufeinanderfolgender Session-/Zustellfehler des aktuellen Hosts.</summary>
    public int ConsecutiveFailureCount => _consecutiveFailures;

    /// <summary>Geheimnisfreies benutzerbezogenes Devin-/MCP-Inventar des aktuellen Backend-Starts, sofern das Plugin eine solche Inventarisierung besitzt.</summary>
    public string? UserToolingInventorySummary => _userToolingInventorySummary;

    /// <summary>Plugin-ID des zuletzt von diesem Host gestarteten Backends; <see langword="null"/> vor dem ersten Sessionstart.</summary>
    public string? ActivePluginId => _activePluginId;

    /// <summary>Geheimnisfreier Anzeigename des aktiven Plugins; <see langword="null"/> vor dem ersten Sessionstart.</summary>
    public string? ActivePluginDisplayName => _activePluginId is null ? null : OrchestrationPluginDisplayNames.Resolve(_activePluginId);

    /// <summary>Die beim letzten Sessionstart gelesene persistierte Plugin-Bindung (unnormalisiert; leer = Legacy/Copilot).</summary>
    public string? BoundSessionPluginId => _boundSessionPluginId;

    /// <summary>Flüchtiger Laufzeitzustand des aktiven Plugins dieses Hosts.</summary>
    public OrchestrationPluginRuntimeState PluginRuntimeState
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_lastUnhandledError))
                return OrchestrationPluginRuntimeState.Faulted;
            if (_hasActiveAgentSession)
                return OrchestrationPluginRuntimeState.Active;
            return _activePluginId is not null ? OrchestrationPluginRuntimeState.Ready : OrchestrationPluginRuntimeState.Inactive;
        }
    }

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
        _currentActivity = "Abschluss findet statt";
        NotifyEventsAvailable();
    }

    /// <summary>Ob dieser Host im kontrollierten Abschluss ist (diagnostisch/testbar).</summary>
    public bool IsControlledCompletionRequested => _controlledCompletionRequested;

    /// <summary>Ob dieser Host für den Pluginwechsel beendet wird/wurde (diagnostisch/testbar).</summary>
    public bool IsPluginSwitchTerminationRequested => _pluginSwitchTerminationRequested;

    /// <summary>Beendet die Session dieses Hosts kontrolliert für den Pluginwechsel (Variante B):
    /// kein fachlicher Drain — ein laufender Turn wird über das schleifeneigene Abbruchtoken
    /// abgebrochen, der Agentenprozess endet kontrolliert, der MCP-Sessionzugang wird widerrufen
    /// und nicht quittierte durable Arbeit (Ereignisbatches wie Benutzer-Zwischenprompts) wird
    /// mit Recovery-/Unsicherheitsmarker auf pending zurückgesetzt. Bereits quittierte oder
    /// abgeschlossene Einträge bleiben unverändert. Die persistierte Session-Bindung bleibt
    /// bewusst erhalten: beim Fehlschlag-Rollback unter der alten Auswahl darf die Alt-Session
    /// über <c>session/load</c> fortgesetzt werden, beim erfolgreichen Wechsel erzwingt die
    /// Plugin-Bindung ohnehin den kontrollierten Neuaufbau. Die Methode kehrt erst zurück,
    /// wenn die Zustellschleife beendet und der Reset durable abgeschlossen ist; sie ist
    /// mehrfachaufruf- und nebenläufigkeitssicher.</summary>
    public async Task TerminateForPluginSwitchAsync(CancellationToken ct = default)
    {
        _pluginSwitchTerminationRequested = true;
        _currentActivity = "Kontrollierte Beendigung für Pluginwechsel";
        try { _loopCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        if (_loopEnded.Task.IsCompleted)
        {
            // Die Schleife endete, bevor der Abbruch wirken konnte (z. B. bereits beendeter
            // Host ohne laufenden Turn). Der Reset ist idempotent und wird hier direkt
            // nachgeholt, damit kein in-flight Stand ungeklärt zurückbleibt.
            await PerformPluginSwitchTerminationResetAsync().ConfigureAwait(false);
            return;
        }

        await _loopEnded.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Führt den Pluginwechsel-Reset genau einmal aus: Prozessende/Tokenwiderruf über
    /// den Session-Teardown sowie durable Rückstellung aller nicht quittierten Ereignisse und
    /// unterbrochenen Benutzer-Zwischenprompts mit Recovery-/Unsicherheitsvermerk.</summary>
    private async Task PerformPluginSwitchTerminationResetAsync()
    {
        if (Interlocked.Exchange(ref _pluginSwitchResetDone, 1) != 0)
            return;

        await TeardownSessionAsync().ConfigureAwait(false);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
            var resetEvents = await store.ResetUnfinishedToPendingAsync(_projectId, CancellationToken.None).ConfigureAwait(false);
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var interruptedPrompts = await db.ProjectOrchestrationUserPrompts
                .Where(x => x.ProjectId == _projectId && x.Status == ProjectOrchestrationUserPromptStatus.Processing)
                .ToListAsync(CancellationToken.None).ConfigureAwait(false);
            foreach (var prompt in interruptedPrompts)
            {
                prompt.Status = ProjectOrchestrationUserPromptStatus.Pending;
                prompt.CompletedUtc = null;
                prompt.DeliveryError = "Der vorherige Zustellversuch wurde durch den Pluginwechsel unterbrochen; der Verarbeitungsstand ist ungeklärt.";
            }

            if (interruptedPrompts.Count > 0)
                await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            await RecordLifecycleAuditAsync("session-terminated-plugin-switch", null, null).ConfigureAwait(false);
            _logger.LogInformation("Orchestrierungs-Session für Projekt {ProjektId} wurde für den Pluginwechsel beendet ({Ereignisse} Ereignisse und {Prompts} Zwischenprompts mit Unsicherheitsvermerk wieder vorgehalten).",
                _projectId, resetEvents, interruptedPrompts.Count);
        }
        catch (Exception ex)
        {
            // Der Reset darf die Beendigung nicht verklemmen: Der durable Stand bleibt durch
            // die Neustart-Recovery (ResetUnfinishedToPending beim Sessionstart) zusätzlich
            // abgesichert; der Fehler ist im Log sichtbar.
            _logger.LogError(ex, "Der Pluginwechsel-Reset für Projekt {ProjektId} konnte nicht vollständig ausgeführt werden; die Neustart-Recovery bleibt als Sicherheitsnetz wirksam.", _projectId);
        }
    }

    /// <summary>Die langlaufende Zustellschleife des Hosts. Sie endet mit dem Abbruchtoken
    /// (Anwendungsende), nach kontrolliertem Abschluss des Moduswechsels oder nach der
    /// angeforderten Beendigung für einen Pluginwechsel.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        // Das schleifeneigene Abbruchtoken erlaubt die Beendigung genau dieses Hosts für den
        // Pluginwechsel, ohne das managerweite Anwendungstoken auszulösen. Alle inneren
        // Zustell-/Wartepfade laufen ausschließlich über dieses verlinkte Token.
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _loopCancellation = linkedCancellation;
        if (_pluginSwitchTerminationRequested)
        {
            // Die Beendigung wurde angefordert, bevor diese Schleife ihr Abbruchtoken angelegt
            // hatte (Startlücke der Task-Ausführung); der Abbruch wird unmittelbar nachgeholt.
            linkedCancellation.Cancel();
        }

        ct = linkedCancellation.Token;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await DeliverPendingEventsAsync(ct).ConfigureAwait(false);
                    _consecutiveFailures = 0;
                    _lastUnhandledError = null;
                    if (!_controlledCompletionRequested)
                        _currentActivity = "Wartet auf Ereignisse";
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
                    var redactedError = OrchestrationSecretRedactor.Redact(ex.Message);
                    _lastUnhandledError = redactedError;
                    _currentActivity = "Fehlerhaft — kontrollierter Neustart wird vorbereitet";
                    _logger.LogError(ex, "Orchestrierungs-Session für Projekt {ProjektId} fehlgeschlagen (Versuch {Versuch}); kontrollierter Neustart folgt.", _projectId, _consecutiveFailures);
                    await TeardownSessionAsync().ConfigureAwait(false);
                    await RecordLifecycleAuditAsync("session-error", ex.GetType().Name, null).ConfigureAwait(false);
                    await RecordTranscriptAsync("error", $"Die Orchestrierungs-Session ist fehlgeschlagen und wird kontrolliert neu gestartet: {redactedError}", null, null).ConfigureAwait(false);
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
            try
            {
                if (_pluginSwitchTerminationRequested)
                {
                    // Variante B: kein Drain, keine Sessionroot-Löschung und keine Bindungslöschung —
                    // die durable Arbeit wird mit Unsicherheitsvermerk wieder vorgehalten; die
                    // Fortsetzung entscheidet sich erst bei der Wiederaufnahme unter der dann
                    // wirksamen Plugin-Auswahl.
                    await PerformPluginSwitchTerminationResetAsync().ConfigureAwait(false);
                }

                if (_controlledCompletionRequested)
                {
                    await TeardownSessionAsync().ConfigureAwait(false);
                    var completionPersisted = await CompleteControlledCompletionAsync().ConfigureAwait(false);
                    await RecordLifecycleAuditAsync("session-controlled-completion", null, null).ConfigureAwait(false);
                    if (completionPersisted)
                    {
                        DeleteSessionRootAfterControlledCompletion();
                    }
                }
            }
            finally
            {
                _loopEnded.TrySetResult();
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
                    // Die Pause unterbindet neue Orchestrierungsschritte — ausdrücklich auch
                    // die Zustellung neuer Benutzer-Zwischenprompts. In Verarbeitung befindliches
                    // ist hier bereits abgeschlossen, weil die Schleife streng sequenziell arbeitet;
                    // vorgehaltene und neue Ereignisse/Prompts bleiben durable gespeichert und
                    // werden nach dem Pausenende gebündelt bzw. in FIFO-Reihenfolge zugestellt.
                    _currentActivity = "Pausiert";
                    break;
                }

                if (!completing && await TryDeliverNextUserPromptAsync(ct).ConfigureAwait(false))
                {
                    // FIFO der Benutzerprompts hat Vorrang vor dem Beginn eines weiteren neuen
                    // Ereignis-Batches. Ein während eines Turns eingehender Prompt kann diesen
                    // Punkt erst nach dessen quittiertem Ende erreichen; dadurch bleibt die
                    // Zustellung asynchron, aber streng turn-sequenziert.
                    continue;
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

    /// <summary>Stellt den ältesten durable vorgehaltenen Benutzer-Zwischenprompt zu, sofern
    /// vorhanden. Die Methode kehrt erst nach dem quittierten Turn-Ende zurück; dadurch kann ein
    /// während eines Ereignis-Turns eingetroffener Prompt diesen Turn niemals unterbrechen.</summary>
    private async Task<bool> TryDeliverNextUserPromptAsync(CancellationToken ct)
    {
        var session = _session ?? throw new InvalidOperationException("Die Orchestrierungs-Session ist nicht gestartet.");
        var sessionKey = _sessionKey ?? throw new InvalidOperationException("Die Orchestrierungs-Session hat keinen Sessionkey.");
        Guid promptId;
        string promptText;
        int attemptCount;

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var queued = await db.ProjectOrchestrationUserPrompts
                .Where(x => x.ProjectId == _projectId && x.Status == ProjectOrchestrationUserPromptStatus.Pending)
                .OrderBy(x => x.CreatedUtc)
                .ThenBy(x => x.Id)
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (queued is null)
                return false;

            queued.Status = ProjectOrchestrationUserPromptStatus.Processing;
            queued.AttemptCount++;
            queued.StartedUtc = DateTimeOffset.UtcNow;
            queued.CompletedUtc = null;
            queued.DeliveryError = null;
            queued.SessionId = sessionKey;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            promptId = queued.Id;
            promptText = queued.PromptText;
            attemptCount = queued.AttemptCount;
        }

        try
        {
            _currentActivity = "Verarbeitet Zwischenprompt des Anwenders";
            var prompt = OrchestrationPromptComposer.BuildUserPrompt(promptText, redelivery: attemptCount > 1);
            await RecordTranscriptAsync("user", promptText, null, sessionKey).ConfigureAwait(false);
            await session.SendPromptAndWaitTurnEndAsync(prompt, ct).ConfigureAwait(false);
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);

            using var completionScope = _scopeFactory.CreateScope();
            var completionDb = completionScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var completed = await completionDb.ProjectOrchestrationUserPrompts.FindAsync([promptId], CancellationToken.None).ConfigureAwait(false);
            if (completed is not null)
            {
                completed.Status = ProjectOrchestrationUserPromptStatus.Completed;
                completed.CompletedUtc = DateTimeOffset.UtcNow;
                completed.DeliveryError = null;
                await completionDb.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }

            _currentActivity = "Wartet auf Ereignisse";
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Die Quittierung ist ungeklärt: Der Prompt wird wie ein Orchestrierungsereignis
            // wieder vorgehalten statt still verworfen oder als sicher zugestellt behandelt zu
            // werden. Die Wiederzustellung trägt über den AttemptCount einen Recovery-Hinweis.
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
            using var failureScope = _scopeFactory.CreateScope();
            var failureDb = failureScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var failed = await failureDb.ProjectOrchestrationUserPrompts.FindAsync([promptId], CancellationToken.None).ConfigureAwait(false);
            if (failed is not null)
            {
                failed.Status = ProjectOrchestrationUserPromptStatus.Pending;
                failed.CompletedUtc = null;
                failed.DeliveryError = OrchestrationSecretRedactor.Redact(ex.Message);
                await failureDb.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw;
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
            _currentActivity = $"Verarbeitet Orchestrierungsbatch ({events.Count} Ereignis{(events.Count == 1 ? string.Empty : "se")})";
            await RecordTranscriptAsync("event-batch", prompt, batchId, sessionKey).ConfigureAwait(false);
            await session.SendPromptAndWaitTurnEndAsync(prompt, ct).ConfigureAwait(false);
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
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
            // der äußeren Schleife übergeben. Bereits eingetroffene Teilantworten bleiben im
            // durable Verlauf sichtbar; die Wiederzustellung erhält den Recovery-Hinweis, weil
            // der Verarbeitungsstand ungeklärt ist.
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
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

    /// <summary>Persistiert die seit dem letzten Turn eingetroffenen ACP-Updates durable in
    /// kuratierter Form. Die Updates werden bewusst erst nach dem quittierten Turn-Ende gelesen;
    /// dadurch ist ihre zeitliche Anzeige an denselben abgeschlossenen Orchestrierungsschritt
    /// gebunden wie die fachliche Wirkung des Turns.</summary>
    private async Task PersistAgentUpdatesAsync(IOrchestrationAgentSession session)
    {
        var updates = session.DrainUpdates();
        if (updates.Count == 0)
            return;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        foreach (var update in updates)
        {
            var mapped = ProjectOrchestrationTranscriptMapper.Map(update);
            if (mapped is null)
                continue;

            db.ProjectOrchestrationTranscriptEntries.Add(new ProjectOrchestrationTranscriptEntry
            {
                ProjectId = _projectId,
                EntryType = mapped.Value.EntryType,
                Text = mapped.Value.Text,
                SessionId = update.SessionId ?? _sessionKey,
                TimestampUtc = update.TimestampUtc,
            });
        }

        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Schreibt einen orchestrierungsseitigen Verlaufseintrag (Initial-, Batch- oder
    /// Fehlerabschnitt) durable. Der Text wurde zuvor durch die Composer/Mapper-Verantwortlichen
    /// kuratiert; Tokenmaterial wird hier niemals ergänzt.</summary>
    private async Task RecordTranscriptAsync(string entryType, string text, Guid? batchId, string? sessionId)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        db.ProjectOrchestrationTranscriptEntries.Add(new ProjectOrchestrationTranscriptEntry
        {
            ProjectId = _projectId,
            EntryType = entryType,
            Text = text,
            SessionId = sessionId ?? _sessionKey,
            BatchId = batchId,
            TimestampUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task EnsureSessionAsync(CancellationToken ct)
    {
        if (_session is not null)
        {
            return;
        }

        // Das Backend wird je Sessionstart über die Factory zur aktuell persistierten
        // Plugin-Auswahl aufgelöst — eine geänderte Auswahl wirkt damit ohne Anwendungsneustart.
        // Unbekannte Auswahlen lehnt die Factory fail-closed ab; der Fehler wird wie jeder
        // Sessionfehler als offener Dauerfehler sichtbar statt still auf ein anderes Plugin
        // oder den klassischen Modus zu fallen.
        var backend = await _backendFactory.CreateForCurrentSelectionAsync(ct).ConfigureAwait(false);

        string? persistedSessionId;
        string? persistedPluginId;
        string globalPrompt;
        string projectPrompt;
        using (var scope = _scopeFactory.CreateScope())
        {
            var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            var promptService = scope.ServiceProvider.GetRequiredService<OrchestrationPromptService>();
            (persistedSessionId, persistedPluginId) = await projectService.GetSessionBindingAsync(_projectId, ct).ConfigureAwait(false);
            globalPrompt = await promptService.GetAsync(ct).ConfigureAwait(false);
            projectPrompt = await projectService.GetOrchestrationPromptAsync(_projectId, ct).ConfigureAwait(false);
        }

        _activePluginId = backend.PluginId;
        _boundSessionPluginId = persistedPluginId;

        var sessionKey = Guid.NewGuid().ToString("N");
        var launch = new OrchestrationAgentProcessLaunch(
            _projectId,
            OrchestrationPromptComposer.BuildSystemPrompt(),
            sessionKey,
            _sessionRootPath);
        var session = await backend.StartAsync(launch, ct).ConfigureAwait(false);
        _userToolingInventorySummary = backend is IOrchestrationUserToolingInventoryDiagnostics inventoryDiagnostics
            ? inventoryDiagnostics.UserToolingInventorySummary
            : null;

        var restarted = false;
        var rebuilt = false;
        try
        {
            // Plugin-Bindung: session/load ist nur zulässig, wenn die persistierte Bindung exakt
            // dem aktuell ausgewählten Plugin entspricht. Legacy-Sessions ohne Plugin-ID gelten
            // als Copilot. Jede Abweichung — auch eine postmigratorische Datenintegritätsverletzung —
            // führt ohne Ladeversuch zum kontrollierten Neuaufbau unter dem aktuellen Plugin.
            var effectiveBoundPluginId = OrchestrationPluginDisplayNames.NormalizeBinding(persistedPluginId, AppSettingService.DefaultOrchestrationPluginId);
            var pluginBindingMatches = string.Equals(effectiveBoundPluginId, backend.PluginId, StringComparison.Ordinal);
            var loadable = !string.IsNullOrWhiteSpace(persistedSessionId) && pluginBindingMatches;
            if (!string.IsNullOrWhiteSpace(persistedSessionId) && !pluginBindingMatches)
            {
                _logger.LogWarning("Die persistierte Orchestrierungs-Session {SessionId} für Projekt {ProjektId} ist an Plugin '{Gebunden}' gebunden, die aktuelle Auswahl ist '{Aktiv}'; kontrollierter Neuaufbau ohne session/load.", persistedSessionId, _projectId, effectiveBoundPluginId, backend.PluginId);
                await RecordLifecycleAuditAsync("session-plugin-mismatch", null, persistedSessionId).ConfigureAwait(false);
                rebuilt = true;
            }

            if (loadable)
            {
                try
                {
                    await session.LoadSessionAsync(persistedSessionId!, ct).ConfigureAwait(false);
                    restarted = true;
                    await RecordLifecycleAuditAsync("session-loaded", null, persistedSessionId).ConfigureAwait(false);
                    _logger.LogInformation("Orchestrierungs-Session {SessionId} für Projekt {ProjektId} geladen.", persistedSessionId, _projectId);
                }
                catch (OrchestrationSessionLoadException ex)
                {
                    // Kontrollierter Neuaufbau: kein blindes Vertrauen in session/load — der
                    // Verarbeitungsstand wird über den durable projektbezogenen Speicher und
                    // die Schnittstelle wiederhergestellt. Derselbe Mechanismus gilt für
                    // CLI-Update (Fingerprint-Mismatch), geändertes COPILOT_HOME/Devin-Home,
                    // Absturz und unzustellbare Sessions.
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
                    await projectService.SetSessionIdAsync(_projectId, newSessionId, CancellationToken.None, pluginId: backend.PluginId).ConfigureAwait(false);
                }

                _boundSessionPluginId = backend.PluginId;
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

            // Ein Prozessabsturz mitten in einem Benutzer-Zwischenprompt hinterlässt dessen
            // durable Zustand als „in Verarbeitung". Weil die Quittierung ungeklärt ist, wird
            // er beim kontrollierten Neustart wieder vorgehalten und mit AttemptCount als
            // mögliche Wiederzustellung markiert — analog zum Ereignis-Recovery-Vertrag. Dies
            // gilt unabhängig davon, ob die Agentensession geladen oder neu aufgebaut wurde.
            using (var resetScope = _scopeFactory.CreateScope())
            {
                var db = resetScope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
                var stalePrompts = await db.ProjectOrchestrationUserPrompts
                    .Where(x => x.ProjectId == _projectId && x.Status == ProjectOrchestrationUserPromptStatus.Processing)
                    .ToListAsync(ct).ConfigureAwait(false);
                foreach (var stalePrompt in stalePrompts)
                {
                    stalePrompt.Status = ProjectOrchestrationUserPromptStatus.Pending;
                    stalePrompt.CompletedUtc = null;
                    stalePrompt.DeliveryError = "Der vorherige Zustellversuch wurde durch einen Neustart unterbrochen.";
                }

                if (stalePrompts.Count > 0)
                    await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            // Der Initialprompt trägt den Steuerungskern als klar markierten Verstärkungsabschnitt
            // sowie die Neustart-Meldung mit der Aufforderung, vorherige Arbeiten fortzusetzen.
            var initialPrompt = OrchestrationPromptComposer.BuildInitialPrompt(restart: restarted && !rebuilt, rebuilt, globalPrompt, projectPrompt);
            await RecordTranscriptAsync("system", initialPrompt, null, sessionKey).ConfigureAwait(false);
            await session.SendPromptAndWaitTurnEndAsync(initialPrompt, ct).ConfigureAwait(false);
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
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
        _hasActiveAgentSession = true;
    }

    /// <summary>Schließt den persistenten Übergang nach dem kontrollierten Beenden ab. Die alte
    /// Session-Id wird verworfen, weil die Agentensession beendet ist; nicht zugestellte durable
    /// Ereignisse bleiben unangetastet vorgehalten.</summary>
    /// <returns><see langword="true"/>, wenn kein durabler Session-Verweis mehr besteht und die
    /// lokalen Sessiondaten freigegeben werden dürfen; sonst <see langword="false"/>.</returns>
    private async Task<bool> CompleteControlledCompletionAsync()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var project = await db.Projects.FindAsync([_projectId], CancellationToken.None).ConfigureAwait(false);
            if (project is null)
                return true;
            if (project.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
                project.OrchestrationTransitionState = ProjectOrchestrationTransitionState.None;
            project.OrchestrationSessionId = null;
            project.OrchestrationSessionPluginId = null;
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation("Kontrollierter Orchestrierungsabschluss für Projekt {ProjektId} abgeschlossen.", _projectId);
            return true;
        }
        catch (Exception ex)
        {
            // Der Übergang darf nicht unklar enden: Der offene Zustand bleibt persistent erhalten
            // und wird beim nächsten Start erneut behandelt; der Fehler ist im Log sichtbar.
            // Erst nach diesem durable abgeschlossenen Übergang darf das COPILOT_HOME-Verzeichnis
            // entfernt werden, damit ein Wiederherstellungslauf nicht auf eine bereits gelöschte,
            // aber weiterhin referenzierte Session zeigt.
            _logger.LogError(ex, "Der kontrollierte Orchestrierungsabschluss für Projekt {ProjektId} konnte nicht persistent abgeschlossen werden.", _projectId);
            return false;
        }
    }

    /// <summary>Entfernt die sessionbezogenen <c>COPILOT_HOME</c>-Daten nach dem durable
    /// abgeschlossenen kontrollierten Session-Ende. Der durable projektbezogene Ereignis- und Verarbeitungsstand in der
    /// Anwendungsdatenbank ist davon bewusst unabhängig; er bleibt für einen späteren Neustart
    /// oder Moduswechsel erhalten. Das Löschen ist best effort, weil die periodische Retention
    /// ein verwaist gebliebenes Verzeichnis spätestens nach sieben Tagen erzwingt.</summary>
    private void DeleteSessionRootAfterControlledCompletion()
    {
        try
        {
            if (Directory.Exists(_sessionRootPath))
            {
                Directory.Delete(_sessionRootPath, recursive: true);
                _logger.LogInformation("Die Sessiondaten der kontrolliert beendeten Orchestrierung für Projekt {ProjektId} wurden entfernt.", _projectId);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Die Sessiondaten der kontrolliert beendeten Orchestrierung für Projekt {ProjektId} konnten nicht sofort entfernt werden; die periodische Retention versucht es erneut.", _projectId);
        }
    }

    private async Task TeardownSessionAsync()
    {
        var session = _session;
        var sessionKey = _sessionKey;
        _session = null;
        _sessionKey = null;
        _hasActiveAgentSession = false;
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
