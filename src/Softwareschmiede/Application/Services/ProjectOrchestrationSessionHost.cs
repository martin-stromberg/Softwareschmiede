using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Geheimnisfreier Nachweisstand eines Session-Teardowns für sicherheitskritische
/// Übergänge. Er ist nur dann belastbar, wenn sowohl das Prozessbaumende nachgewiesen als auch
/// der MCP-Sessionzugang widerrufen wurde.</summary>
/// <param name="ProcessTreeEnded">Ob der Agentenprozessbaum nachweisbar nicht mehr existiert.</param>
/// <param name="TokenRevoked">Ob der interne MCP-Sessionzugang widerrufen wurde.</param>
/// <param name="Failure">Geheimnisfreie Fehlerbeschreibung bei fehlendem Nachweis.</param>
public sealed record OrchestrationSessionTeardownEvidence(bool ProcessTreeEnded, bool TokenRevoked, string? Failure)
{
    /// <summary>Ob der Teardown als sicher nachgewiesen gilt.</summary>
    public bool IsReliable => ProcessTreeEnded && TokenRevoked;
}

/// <summary>Der Agenten-Turn hat die verbindliche Turn-Frist überschritten, ohne dass ein
/// quittiertes Turn-Ende eintraf. Die Zustellung gilt damit als nicht quittiert; der Host
/// behandelt den Fehler wie jeden Session-/Zustellfehler als kontrollierten Neuaufbau mit
/// Unsicherheitsmarker — ein hängender Turn blockiert die Folgezustellungen niemals unbegrenzt.</summary>
public sealed class OrchestrationTurnTimeoutException : Exception
{
    /// <summary>Erstellt die Ausnahme.</summary>
    public OrchestrationTurnTimeoutException(string message)
        : base(message)
    {
    }
}

/// <summary>Die Etablierung der Agenten-Session (Prozessstart/ACP-Handshake,
/// <c>session/load</c> oder <c>session/new</c>) hat die verbindliche Zeitkappe überschritten.
/// Sie wird wie ein Sessionfehler kontrolliert behandelt statt die Zustellschleife unbegrenzt
/// und für den Watchdog unsichtbar zu blockieren.</summary>
public sealed class OrchestrationSessionEstablishmentTimeoutException : Exception
{
    /// <summary>Erstellt die Ausnahme.</summary>
    public OrchestrationSessionEstablishmentTimeoutException(string message)
        : base(message)
    {
    }
}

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

    /// <summary>Verbindliche Turn-Frist der produktiven Laufzeit: Ein Agenten-Turn ohne
    /// quittiertes Turn-Ende wird nach dieser Dauer als hängend behandelt und kontrolliert
    /// beendet. Die Frist liegt mit großem Abstand unter dem reproduzierten Erprobungsschaden
    /// (19 Minuten ohne jede Reaktion) und mit ebenso großem Abstand über plausiblen
    /// Bearbeitungszeiten reiner Vermittlungsturns; sie ist über den Konstruktor injizierbar.</summary>
    private static readonly TimeSpan DefaultTurnTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Produktives, fest begrenztes Sammelfenster frischer Orchestrierungsereignisse.
    /// Zwei Sekunden sind klein gegenüber dem minütlichen Pull-Takt und für die asynchrone
    /// Hintergrundverarbeitung praktisch unspürbar, aber groß genug, die unmittelbar aufeinanderfolgenden
    /// Aufnahmeschritte eines typischen Pull-Bursts einzusammeln. Die Deadline wird am durable
    /// Aufnahmezeitpunkt des ältesten Pending-Ereignisses verankert und startet bei weiteren
    /// Ereignissen niemals erneut.</summary>
    public static readonly TimeSpan DefaultEventBatchCollectionWindow = TimeSpan.FromSeconds(2);

    /// <summary>Best-effort-Intervall der durable in-turn-Verlaufspersistenz. Es schreibt nur bei
    /// tatsächlich neu beobachteten Updates und bündelt diese in einer einzigen SaveChanges-Einheit;
    /// das Intervall verkürzt damit die Verlust- und Wartezeit bis zur ersten sichtbaren Karte, ohne
    /// pro Transportfragment eine eigene Datenbankoperation zu erzeugen.</summary>
    private static readonly TimeSpan LiveTranscriptPersistenceInterval = TimeSpan.FromMilliseconds(500);

    private readonly Guid _projectId;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOrchestrationAgentBackendFactory _backendFactory;
    private readonly IOrchestrationMcpServer _mcpServer;
    private readonly string _sessionRootPath;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);

    private readonly TimeSpan _idleWaitInterval;
    private readonly TimeSpan _tokenRevocationTimeout;
    private readonly TimeSpan _turnTimeout;
    private readonly TimeSpan _minimumErrorBackoff;
    private readonly TimeSpan _eventBatchCollectionWindow;
    private readonly Func<string, Task>? _cleanupFailureHook;
    private long _turnStartedUtcTicks;
    private long _turnStartedTimestamp;
    private long _sessionEstablishmentStartedUtcTicks;
    private long _sessionEstablishmentStartedTimestamp;
    private IOrchestrationAgentSession? _session;
    private string? _sessionKey;
    private int _consecutiveFailures;
    private int _consecutiveIdenticalFailures;
    private volatile string? _lastErrorSignature;
    private volatile IReadOnlyList<string> _sessionPathPollutionEntries = Array.Empty<string>();
    private int _abandonedEstablishmentCleanupsInFlight;
    private int _watchdogAbortCount;
    private int _watchdogAbortSignaled;
    private long _recoveryHintUpToSequence;
    private volatile bool _controlledCompletionRequested;
    private volatile bool _pluginSwitchTerminationRequested;
    private volatile bool _watchdogAbortRequested;
    private int _pluginSwitchResetDone;
    private int _pluginSwitchDurableResetDone;
    private volatile CancellationTokenSource? _loopCancellation;
    private readonly TaskCompletionSource _loopEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string _currentActivity = "Wird initialisiert";
    private volatile string? _lastUnhandledError;
    private volatile string? _userToolingInventorySummary;
    private volatile string? _activePluginId;
    private volatile string? _boundSessionPluginId;
    private volatile bool _hasActiveAgentSession;
    private volatile string? _sessionOrchestrationRulebook;
    private volatile bool _sessionIsUserPromptOnly;
    private volatile OrchestrationSessionTeardownEvidence? _pluginSwitchTeardownEvidence;
    private readonly object _pendingTeardownReferencesSync = new();
    private readonly List<PendingTeardownReference> _pendingTeardownReferences = [];
    private readonly SemaphoreSlim _teardownRetryGate = new(1, 1);
    private readonly SemaphoreSlim _teardownOperationGate = new(1, 1);
    private readonly object _transcriptTurnsSync = new();
    private readonly List<ProjectOrchestrationTranscriptTurnBuffer> _transcriptTurnBuffers = [];
    private readonly SemaphoreSlim _transcriptPersistenceGate = new(1, 1);
    private ProjectOrchestrationTranscriptTurnBuffer? _activeTranscriptTurn;
    private bool _disposed;

    /// <summary>Nicht-geheime Referenz eines aus der aktiven Session überführten Teardowns.
    /// Mehrere solcher Referenzen können gleichzeitig offen sein (z. B. nach einem unbewiesenen
    /// Fehler-Teardown und einem späteren erneuten Sessionaufbau); keine darf durch eine jüngere
    /// Referenz überschrieben werden, bevor Prozessende und Tokenwiderruf nachgewiesen sind.</summary>
    private sealed class PendingTeardownReference(IOrchestrationAgentSession? session, string? sessionKey)
    {
        internal IOrchestrationAgentSession? Session { get; } = session;
        internal string? SessionKey { get; } = sessionKey;
        // Eine Referenz ganz ohne Session-Objekt entsteht nur, wenn der aktive Sessionbestand
        // bereits vor dem Teardown leer war (insbesondere ein verwaister, zeitlich gekappter
        // backend-start, dessen Ergebnis nie in den aktiven Bestand zurückkehrte). Dieser Fall
        // ist nicht vakuum-artig „bewiesen": Solange der gekappte Start noch nicht abgeschlossen
        // nachgeräumt ist, sperrt der hostweite Zähler der in-flight-Nachräumungen die gesamte
        // Evidence (HasUnprovenTeardowns/PruneAndAggregate), und eine verspätet materialisierte
        // Session wird als reale eigene Referenz mit echtem Prozessnachweis nachregistriert.
        internal volatile bool ProcessTreeEnded = session is null;
        internal volatile bool TokenRevoked = sessionKey is null;
        internal volatile string? ProcessError;
        internal volatile string? TokenError;
        internal bool IsReliable => ProcessTreeEnded && TokenRevoked;
    }

    /// <summary>Erstellt den Host eines Projekts.</summary>
    public ProjectOrchestrationSessionHost(
        Guid projectId,
        IServiceScopeFactory scopeFactory,
        IOrchestrationAgentBackendFactory backendFactory,
        IOrchestrationMcpServer mcpServer,
        string sessionRootPath,
        ILogger logger,
        TimeSpan? idleWaitInterval = null,
        TimeSpan? sessionDisposeTimeout = null,
        TimeSpan? tokenRevocationTimeout = null,
        TimeSpan? turnTimeout = null,
        Func<string, Task>? cleanupFailureHook = null,
        TimeSpan? minimumErrorBackoff = null,
        TimeSpan? eventBatchCollectionWindow = null)
    {
        _projectId = projectId;
        _scopeFactory = scopeFactory;
        _backendFactory = backendFactory;
        _mcpServer = mcpServer;
        _sessionRootPath = sessionRootPath;
        _logger = logger;
        _idleWaitInterval = idleWaitInterval ?? IdleWaitInterval;
        _sessionDisposeTimeout = sessionDisposeTimeout ?? SessionDisposeTimeout;
        _tokenRevocationTimeout = tokenRevocationTimeout ?? TokenRevocationTimeout;
        _turnTimeout = turnTimeout ?? DefaultTurnTimeout;
        _minimumErrorBackoff = minimumErrorBackoff ?? MinimumBackoff;
        _eventBatchCollectionWindow = eventBatchCollectionWindow ?? DefaultEventBatchCollectionWindow;
        if (_eventBatchCollectionWindow < TimeSpan.Zero)
            throw new InvalidOperationException("Das Ereignis-Sammelfenster darf nicht negativ sein.");
        _cleanupFailureHook = cleanupFailureHook;
    }

    /// <summary>Die aktuelle ACP-SessionId des laufenden Agenten (diagnostisch).</summary>
    public string? CurrentSessionId => _session?.SessionId;

    /// <summary>Endanwender-verständliche aktuelle Aktivität des Hosts (thread-sicher gelesen).</summary>
    public string CurrentActivity => _currentActivity;

    /// <summary>Letzter nicht behandelter, weiterhin offener Dauerfehler des Hosts; <see langword="null"/> im fehlerfreien Lauf.</summary>
    public string? LastUnhandledError => _lastUnhandledError;

    /// <summary>Die verbindliche Turn-Frist dieses Hosts (produktiv zehn Minuten; in Tests kürzer injizierbar).</summary>
    public TimeSpan TurnTimeout => _turnTimeout;

    /// <summary>Ob aktuell ein Agenten-Turn auf sein quittiertes Ende wartet (diagnostisch/watchdog-seitig).</summary>
    public bool IsTurnInProgress => Interlocked.Read(ref _turnStartedUtcTicks) != 0;

    /// <summary>Der Startzeitpunkt des aktuell laufenden Turns; <see langword="null"/>, wenn kein Turn läuft (diagnostisch).</summary>
    public DateTimeOffset? CurrentTurnStartedUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _turnStartedUtcTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>Monoton gemessenes Alter des aktuell laufenden Turns; <see langword="null"/>, wenn kein
    /// Turn läuft. Die Watchdog-Altersentscheidung verwendet ausschließlich diese systemzeit-unabhängige
    /// Zeitquelle, damit eine Wanduhr-Korrektur weder einen gesunden Turn künstlich altern lässt noch
    /// eine echte Blockade verzögert.</summary>
    public TimeSpan? CurrentTurnElapsed
    {
        get
        {
            var timestamp = Interlocked.Read(ref _turnStartedTimestamp);
            return timestamp == 0 ? null : Stopwatch.GetElapsedTime(timestamp);
        }
    }

    /// <summary>Monoton gemessenes Alter einer gerade laufenden Session-Etablierung
    /// (Backendstart/ACP-Handshake, <c>session/load</c> oder <c>session/new</c>). Sie macht auch
    /// Hänge vor dem ersten Prompt für den Watchdog sichtbar.</summary>
    public TimeSpan? CurrentSessionEstablishmentElapsed
    {
        get
        {
            var timestamp = Interlocked.Read(ref _sessionEstablishmentStartedTimestamp);
            return timestamp == 0 ? null : Stopwatch.GetElapsedTime(timestamp);
        }
    }

    /// <summary>Anzahl der watchdog-seitig erkannten Turn-/Etablierungsblockaden dieses logischen
    /// Host-Lebenszyklus. Die Zahl wird beim evidenzsicheren Ersatzhost übernommen und erst nach
    /// einem erfolgreich quittierten fachlichen Verarbeitungsschritt zurückgesetzt.</summary>
    public int WatchdogAbortCount => Volatile.Read(ref _watchdogAbortCount);

    /// <summary>Übernimmt das Fehlergedächtnis eines evidenzsicher ersetzten Vorgängerhosts.</summary>
    internal void InheritWatchdogAbortCount(int count)
    {
        if (count > 0)
            Interlocked.Add(ref _watchdogAbortCount, count);
    }

    /// <summary>Ob noch mindestens ein verworfener Agent ohne vollständigen Prozess-/Token-Nachweis
    /// existiert. Solange das der Fall ist, darf für dieses Projekt kein Ersatzagent starten.</summary>
    public bool HasUnprovenTeardowns
    {
        get
        {
            // Ein zeitlich gekappter, noch nicht abgeschlossen nachgeräumter Etablierungsstart
            // ist selbst ein unbewiesener Zustand: Erst wenn die verwaiste Task beendet und ihr
            // etwaiges Ergebnis als reale Teardown-Referenz nachgewiesen ist, darf ein Ersatz
            // starten — sonst wäre der Prozessnachweis vakuum-artig ohne je einen Prozess
            // geprüft zu haben.
            if (Volatile.Read(ref _abandonedEstablishmentCleanupsInFlight) > 0)
                return true;
            lock (_pendingTeardownReferencesSync)
            {
                return _pendingTeardownReferences.Any(x => !x.IsReliable);
            }
        }
    }

    /// <summary>Bricht die Zustellschleife dieses Hosts aus watchdog-seitigem Anlass ab, ohne
    /// Pluginwechsel- oder kontrollierte-Abschluss-Semantik zu setzen. Der Abbruch ist die
    /// defense-in-depth-Behandlung einer Turn-Blockade, die das schleifeninterne Turn-Timeout
    /// nicht rechtzeitig beendet hat: Die Schleife endet kontrolliert, der durable Stand bleibt
    /// unverändert vorgehalten und der periodische Rescan belebt den Host im Folgetakt neu.</summary>
    public void RequestWatchdogAbort()
    {
        _watchdogAbortRequested = true;
        if (Interlocked.CompareExchange(ref _watchdogAbortSignaled, 1, 0) == 0)
        {
            // Der Backstop besitzt ein eigenes Fehlergedächtnis: Erst ein später erfolgreich
            // quittierter fachlicher Verarbeitungsschritt löscht es wieder. Beim evidenzsicheren
            // Ersatzhost wird der Zähler übernommen, sodass ein struktureller hang→abort→revive-
            // Zyklus nicht zählerlos von vorn beginnt.
            Interlocked.Increment(ref _watchdogAbortCount);
            Interlocked.Increment(ref _consecutiveFailures);
            _lastUnhandledError ??= "Der Watchdog hat eine überzogene Blockade der Orchestrierungs-Verarbeitung erkannt und bricht den Host kontrolliert ab.";
        }
        _currentActivity = "Watchdog-Abbruch nach überzogener Verarbeitungsblockade";
        try { _loopCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>Anzahl aufeinanderfolgender Session-/Zustellfehler des aktuellen Hosts.</summary>
    public int ConsecutiveFailureCount => Volatile.Read(ref _consecutiveFailures);

    /// <summary>Anzahl aufeinanderfolgender <em>identischer</em> Session-/Zustellfehler des aktuellen
    /// Hosts (Issue #604): Die Signatur ist der geheimnisredigierte Fehlertext. Ab der Eskalationsschwelle
    /// (<see cref="OrchestrationErrorEscalationPolicy.EscalationThreshold"/>) gilt der Fehler als
    /// deterministischer, nicht selbstheilender Dauerfehler — der Neustart-Takt verlängert sich
    /// eskalierend und der Zustand wird für die zentral sichtbare Meldung der Projektansicht
    /// freigegeben. 0, wenn keine identische Wiederholung vorliegt.</summary>
    public int IdenticalFailureEscalationCount => Volatile.Read(ref _consecutiveIdenticalFailures);

    /// <summary>Session-interne PATH-Einträge der zuletzt erkannten Benutzerumgebungs-Verschmutzung
    /// (Issue #604); leer, wenn kein Befund vorliegt. Der Befund ist ein reiner Anzeigefakt — die
    /// Anwendung verändert die Benutzer-Registry niemals selbst.</summary>
    public IReadOnlyList<string> SessionPathPollutionEntries => _sessionPathPollutionEntries;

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
        _currentActivity = "Kontrollierter Abschluss der Sessions läuft";
        NotifyEventsAvailable();
    }

    /// <summary>Ob dieser Host im kontrollierten Abschluss ist (diagnostisch/testbar).</summary>
    public bool IsControlledCompletionRequested => _controlledCompletionRequested;

    /// <summary>Ob dieser Host für den Pluginwechsel beendet wird/wurde (diagnostisch/testbar).</summary>
    public bool IsPluginSwitchTerminationRequested => _pluginSwitchTerminationRequested;

    /// <summary>Nachweisstand des für den Pluginwechsel ausgeführten Teardowns; <see langword="null"/>, solange er nicht abgeschlossen ist.</summary>
    public OrchestrationSessionTeardownEvidence? PluginSwitchTeardownEvidence => _pluginSwitchTeardownEvidence;

    /// <summary>Nachträgliche begrenzte Nachprüfung und Wiederholung des Pluginwechsel-Teardown-Nachweises
    /// für den Quarantäne-Reaper. Prozessende und Tokenwiderruf sind getrennte Nachweise: Das
    /// Prozessende wird dynamisch über die beim Teardown behaltene nicht-geheime Session-Referenz
    /// erneut gelesen (das Produktivbackend prüft dabei die gespeicherten Root-/Kind-PIDs, sodass ein
    /// transienter Nachweisfehler nicht terminal ist); der MCP-Tokenwiderruf wird idempotent erneut
    /// ausgeführt, solange er nicht nachgewiesen ist. Ein bereits zuverlässiger Nachweis wird niemals
    /// verändert oder zurückgenommen. Rückgabe: der aktualisierte Nachweisstand;
    /// <see langword="null"/>, solange noch kein Pluginwechsel-Teardown ausgeführt wurde.</summary>
    public async Task<OrchestrationSessionTeardownEvidence?> RetryTeardownEvidenceAsync(CancellationToken ct = default)
    {
        var evidence = await RetryTeardownEvidenceCoreAsync(ct).ConfigureAwait(false);
        if (evidence?.IsReliable == true)
        {
            // Der nachträglich vollständige Nachweis ist der verbindliche Punkt, an dem die beim
            // ersten Teardown bewusst verschobene durable Rückstellung nachgeholt wird: Erst jetzt
            // ist ausgeschlossen, dass der Alt-Agent noch läuft oder sein MCP-Zugang noch wirkt.
            // Der Aufruf erfolgt außerhalb des Retry-Gates — die Rückstellung besitzt ihren eigenen
            // Einmal-Schutz und berührt weder Teardown- noch Retry-Serialisierung (keine Rekursion).
            await PerformDurablePluginSwitchResetAsync().ConfigureAwait(false);
        }
        return evidence;
    }

    private async Task<OrchestrationSessionTeardownEvidence?> RetryTeardownEvidenceCoreAsync(CancellationToken ct)
    {
        await _teardownRetryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            PendingTeardownReference[] references;
            lock (_pendingTeardownReferencesSync)
            {
                references = _pendingTeardownReferences.Where(x => !x.IsReliable).ToArray();
            }

            // Solange der erste Teardown noch keine Referenz hinterlegt und keinen Nachweisstand
            // veröffentlicht hat, gibt es nichts Belastbares nachzuprüfen. Sobald eine Referenz
            // existiert, darf der Reaper dagegen auch dann eingreifen, wenn der Erstpfad vor
            // seiner eigenen Evidence-Veröffentlichung überlaufen ist.
            if (references.Length == 0)
            {
                var existing = _pluginSwitchTeardownEvidence;
                if (existing is null || existing.IsReliable)
                    return existing;
            }

            await ProcessTeardownReferencesUnderGateAsync(references, ct, "Der nachträgliche MCP-Tokenwiderruf für Projekt {ProjektId} ist erneut fehlgeschlagen. Fehler: {Fehler}").ConfigureAwait(false);

            var refreshed = PruneAndAggregatePendingTeardownEvidence();
            if (_pluginSwitchTerminationRequested)
                _pluginSwitchTeardownEvidence = refreshed;
            if (refreshed.IsReliable)
            {
                _logger.LogInformation("Der Teardown-Nachweis der Orchestrierungs-Session für Projekt {ProjektId} wurde nachträglich vollständig erbracht (Prozessende und Tokenwiderruf).", _projectId);
            }
            return refreshed;
        }
        finally
        {
            _teardownRetryGate.Release();
        }
    }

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
    /// unterbrochenen Benutzer-Zwischenprompts mit Recovery-/Unsicherheitsvermerk. Die durable
    /// Rückstellung erfolgt ausschließlich nach vollständig reliablem Teardown-Nachweis
    /// (Reihenfolgeinvariante „erst Prozessende/Tokenwiderruf, dann durable Rückstellung"):
    /// Ist der Nachweis unvollständig, bleibt der durable Verarbeitungsstand zunächst unverändert
    /// und die Rückstellung wird nachgeholt, sobald der Quarantäne-Reaper über
    /// <see cref="RetryTeardownEvidenceAsync"/> den vollständigen Nachweis nachträglich erbringt.</summary>
    private async Task PerformPluginSwitchTerminationResetAsync()
    {
        if (Interlocked.Exchange(ref _pluginSwitchResetDone, 1) != 0)
            return;

        var evidence = await TeardownSessionAsync().ConfigureAwait(false);
        if (!evidence.IsReliable)
        {
            // Kein durable Reset vor dem vollständigen Nachweis: Ein möglicherweise noch laufender
            // Alt-Agent oder noch wirksamer MCP-Zugang darf niemals auf einen bereits als
            // unverarbeitet markierten durable Stand treffen. Das Projekt wird über den
            // Beendigungsausgang quarantäniert; der Reaper holt den Reset nach dem nachträglich
            // vollständigen Nachweis kontrolliert nach.
            _logger.LogWarning("Der Pluginwechsel-Teardown für Projekt {ProjektId} ist nicht vollständig nachgewiesen ({Fehler}); die durable Rückstellung von Ereignissen und Zwischenprompts wird bis zum nachträglich vollständigen Nachweis verschoben.",
                _projectId, evidence.Failure ?? "unbekannt");
            return;
        }

        await PerformDurablePluginSwitchResetAsync().ConfigureAwait(false);
    }

    /// <summary>Führt die durable Rückstellung des Pluginwechsels (Ereignisse und unterbrochene
    /// Benutzer-Zwischenprompts mit Recovery-/Unsicherheitsvermerk) genau einmal aus. Sie darf
    /// erst aufgerufen werden, nachdem der Teardown-Nachweis vollständig reliable ist — entweder
    /// unmittelbar im ersten Teardown oder nachträglich nach dem vollständigen Reaper-Nachweis.
    /// Die Methode ist idempotent und nebenläufigkeitssicher; schlägt sie fehl, wird der
    /// Einmal-Schutz wieder freigegeben, damit ein späterer Nachweis-Retry sie erneut versuchen
    /// kann (die Teiloperationen selbst sind ohnehin idempotent).</summary>
    private async Task PerformDurablePluginSwitchResetAsync()
    {
        if (!_pluginSwitchTerminationRequested)
            return;
        if (Interlocked.Exchange(ref _pluginSwitchDurableResetDone, 1) != 0)
            return;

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
            // abgesichert; der Fehler ist im Log sichtbar. Der Einmal-Schutz wird wieder
            // freigegeben, damit ein späterer Nachweis-Retry die Rückstellung erneut versuchen
            // kann — die Teiloperationen sind idempotent, ein erneuter Versuch ist ungefährlich.
            Interlocked.Exchange(ref _pluginSwitchDurableResetDone, 0);
            _logger.LogError("Der Pluginwechsel-Reset für Projekt {ProjektId} konnte nicht vollständig ausgeführt werden; die Neustart-Recovery bleibt als Sicherheitsnetz wirksam und der nachträgliche Nachweis-Retry versucht die Rückstellung erneut. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
        }
    }

    /// <summary>Die langlaufende Zustellschleife des Hosts. Sie endet mit dem Abbruchtoken
    /// (Anwendungsende), nach kontrolliertem Abschluss des Moduswechsels oder nach der
    /// angeforderten Beendigung für einen Pluginwechsel.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var applicationCt = ct;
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
            // Proaktive Verschmutzungserkennung beim Hoststart (Issue #604): Ein bereits
            // verschmutzter Benutzer-PATH ist eine latente Gefährdung jedes künftigen
            // Anwendungsneustarts, auch wenn die aktuelle Session fehlerfrei liefe. Der Befund
            // wird früh sichtbar vorgehalten (Snapshot → Projektansicht) und durable im Audit
            // festgehalten — er verändert selbst niemals die Benutzer-Registry.
            try
            {
                var startupPollution = OrchestrationUserEnvironmentInspector.Inspect();
                if (startupPollution.IsPolluted)
                {
                    _sessionPathPollutionEntries = startupPollution.PersistedUserEntries.Count > 0
                        ? startupPollution.PersistedUserEntries
                        : startupPollution.ProcessEntries;
                    _logger.LogWarning(
                        "PATH-Verschmutzung durch Orchestrierungs-Sessionverzeichnisse erkannt (Projekt {ProjektId}): persistiert [{Persistiert}], im Prozess geerbt [{Prozess}]. Der Anwender wird in der Projektansicht zur geführten Bereinigung aufgefordert.",
                        _projectId,
                        string.Join("; ", startupPollution.PersistedUserEntries),
                        string.Join("; ", startupPollution.ProcessEntries));
                    await RecordLifecycleAuditAsync("session-path-pollution-detected", null, null).ConfigureAwait(false);
                }
            }
            catch (Exception inspectionEx)
            {
                // Die Erkennung ist best effort: Ein Fehler der Inspektion selbst (z. B. ein
                // nicht lesbarer Registry-Zweig) darf den Sessionstart niemals gefährden.
                _logger.LogWarning("Die PATH-Verschmutzungserkennung für Projekt {ProjektId} konnte nicht ausgeführt werden: {Fehler}", _projectId, DescribeExceptionSecretFree(inspectionEx));
            }

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await DeliverPendingEventsAsync(ct).ConfigureAwait(false);
                    // Der Fehlerzustand wird bewusst nicht allein deshalb gelöscht, weil die Queue
                    // gerade leer ist oder ein Schleifendurchlauf ohne Arbeit endete. Erst ein
                    // erfolgreich quittierter fachlicher Verarbeitungsschritt ruft MarkDeliverySucceeded().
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
                    Interlocked.Increment(ref _consecutiveFailures);
                    var redactedError = OrchestrationSecretRedactor.Redact(ex.Message);

                    // Issue #604: Deterministisch identische, nicht selbstheilende Dauerfehler werden
                    // von transienten Fehlern unterschieden. Die Signatur ist der redigierte Fehlertext —
                    // ein unveränderter Konfigurationsfehler (z. B. die fail-closed-Executable-Mehrdeutigkeit
                    // durch die PATH-Verschmutzung) erzeugt über jeden Neustart exakt denselben Text,
                    // während transiente Fehler in der Regel variieren oder ausbleiben.
                    var identicalCount = OrchestrationErrorEscalationPolicy.NextIdenticalCount(
                        _lastErrorSignature, redactedError, Volatile.Read(ref _consecutiveIdenticalFailures));
                    _lastErrorSignature = redactedError;
                    Interlocked.Exchange(ref _consecutiveIdenticalFailures, identicalCount);
                    var escalated = OrchestrationErrorEscalationPolicy.IsEscalated(identicalCount);

                    // Die Verschmutzungserkennung läuft best effort und niemals werfend: Sie ist
                    // Diagnosezugabe, niemals ein eigener Fehlerpfad. Der Befund wird bei jedem
                    // Fehlschlag erneuert, damit eine vom Anwender durchgeführte Bereinigung in der
                    // Anzeige zeitnah wieder verschwindet.
                    var pollution = OrchestrationUserEnvironmentInspector.Inspect();
                    _sessionPathPollutionEntries = pollution.PersistedUserEntries.Count > 0
                        ? pollution.PersistedUserEntries
                        : pollution.ProcessEntries;

                    _lastUnhandledError = escalated
                        ? BuildEscalatedDurableErrorText(redactedError, identicalCount, pollution)
                        : redactedError;
                    _currentActivity = escalated
                        ? "Deterministischer Dauerfehler — eskalierter Neustart-Takt, Ursachenbehebung erforderlich"
                        : "Fehlerhaft — kontrollierter Neustart wird vorbereitet";
                    _logger.LogError("Orchestrierungs-Session für Projekt {ProjektId} fehlgeschlagen (Versuch {Versuch}, identisch in Folge {Identisch}); kontrollierter Neustart folgt. Fehler: {Fehler}", _projectId, _consecutiveFailures, identicalCount, DescribeExceptionSecretFree(ex));
                    if (escalated && identicalCount == OrchestrationErrorEscalationPolicy.EscalationThreshold)
                    {
                        _logger.LogError("Die Orchestrierungs-Session für Projekt {ProjektId} erreicht die Eskalationsschwelle deterministischer Dauerfehler ({Anzahl} identische Fehlschläge in Folge); der Neustart-Takt verlängert sich und der Zustand wird zentral sichtbar eskaliert.", _projectId, identicalCount);
                    }

                    // Der Cleanup-/Audit-Teil der Fehlerbehandlung ist selbst vollständig
                    // abgesichert: Ein Fehler hier (z. B. ein lock-konkurrenzierter Datenbankzugriff
                    // oder ein Teardown-Fehler) darf die Schleife niemals lautlos beenden — sonst
                    // erfolgte der angekündigte kontrollierte Neustart nicht. Jeder Teilschritt
                    // ist einzeln nicht-werfend gekapselt; Backoff und Fortsetzung werden in
                    // jedem Fall erreicht. Zusatzfehler werden sichtbar eskaliert statt verschluckt.
                    OrchestrationSessionTeardownEvidence? teardownEvidence = null;
                    await RunErrorCleanupStepAsync("teardown-after-error", async () => teardownEvidence = await TeardownSessionAsync().ConfigureAwait(false)).ConfigureAwait(false);
                    if (teardownEvidence?.IsReliable == false)
                    {
                        // Der Neuaufbau ist evidenz-gated: Ein möglicherweise noch laufender
                        // Alt-Agent oder noch wirksamer MCP-Zugang darf niemals parallel zu einem
                        // Ersatzagenten auf dasselbe Projekt wirken. Der Fehlerzustand bleibt
                        // sichtbar; der nächste Schleifenversuch prüft den Nachweis erneut, bevor
                        // überhaupt ein Backend erzeugt wird.
                        _lastUnhandledError = "Der vorherige Agent ist nicht nachweisbar vollständig beendet ("
                            + (teardownEvidence.Failure ?? "Teardown-Nachweis unvollständig")
                            + "); ein Ersatzstart wird bis zum vollständigen Nachweis zurückgehalten.";
                        _currentActivity = "Wartet auf den vollständigen Beendigungsnachweis des vorherigen Agenten";
                        _logger.LogWarning("Der Ersatzstart der Orchestrierungs-Session für Projekt {ProjektId} wird evidenz-gated zurückgehalten: {Fehler}", _projectId, teardownEvidence.Failure ?? "Teardown-Nachweis unvollständig");
                    }
                    await RecordLifecycleAuditAsync("session-error", ex.GetType().Name, null).ConfigureAwait(false);
                    if (escalated && identicalCount == OrchestrationErrorEscalationPolicy.EscalationThreshold)
                        await RecordLifecycleAuditAsync("session-error-escalated", ex.GetType().Name, null).ConfigureAwait(false);

                    // Transkript-Disziplin der Eskalation (Issue #604): Solange der Fehler transient
                    // wirkt, dokumentiert jeder Fehlschlag seinen kontrollierten Neustart. Sobald der
                    // Dauerfehler eskaliert ist, würde dieselbe Meldung im gleichen Takt endlos
                    // wiederholt — genau diese beobachtete Transkript-Flut ohne Informationsgehalt.
                    // Es bleiben der Eskalationsübergang selbst sowie jede Signaturänderung sichtbar;
                    // die identischen Wiederholungsfehlschläge danach sind über den eskalierenden
                    // Dauerfehlertext (mit Wiederholungszähler) und den Audit-Eintrag jederzeit
                    // nachweisbar, ohne das Transkript zuzusetzen.
                    var suppressIdenticalTranscript = escalated && identicalCount > OrchestrationErrorEscalationPolicy.EscalationThreshold;
                    if (!suppressIdenticalTranscript)
                    {
                        var transcriptText = escalated
                            ? $"Die Orchestrierungs-Session ist zum {identicalCount}. Mal in Folge mit demselben Fehler fehlgeschlagen und wird kontrolliert neu gestartet — der Neustart-Takt verlängert sich eskalierend, bis die Ursache behoben ist: {redactedError}"
                            : $"Die Orchestrierungs-Session ist fehlgeschlagen und wird kontrolliert neu gestartet: {redactedError}";
                        await RunErrorCleanupStepAsync("transcript-after-error", async () => await RecordTranscriptAsync("error", transcriptText, null, null).ConfigureAwait(false)).ConfigureAwait(false);
                    }

                    // Eskalierende Backoff-Kappe: transient 5 Minuten (bisheriger Produktivwert),
                    // ab der Eskalationsschwelle 15 Minuten, in der vollen Eskalation 60 Minuten —
                    // der Neustart wird niemals endlos im gleichen festen Takt wiederholt, heilt aber
                    // nach einer externen Ursachenbehebung ohne manuellen Eingriff selbst.
                    var backoffCap = OrchestrationErrorEscalationPolicy.EffectiveMaximumBackoff(identicalCount);
                    var backoff = TimeSpan.FromTicks(Math.Min(_minimumErrorBackoff.Ticks * (1L << Math.Min(_consecutiveFailures - 1, 6)), backoffCap.Ticks));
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
        catch (Exception ex)
        {
            // Äußerster Fang der Schleife (defense in depth): Nach den inneren Absicherungen
            // sollte hier nichts mehr ankommen — doch selbst ein nicht enumerierbarer Fehler
            // außerhalb der inneren Blöcke darf den Host niemals lautlos enden lassen. Der
            // Endzustand wird sichtbar eskaliert (Aktivität, Dauerfehler, Protokoll); der
            // periodische Watchdog belebt den Host über den durable Stand wieder.
            var redactedFatal = OrchestrationSecretRedactor.Redact(ex.Message);
            _lastUnhandledError = "Die Orchestrierungs-Schleife endete nach einem schwerwiegenden Fehler außerhalb der abgesicherten Pfade: " + redactedFatal;
            _currentActivity = "Schwerwiegender Fehler — Wiederbelebung durch den Watchdog";
            _logger.LogError("Die Orchestrierungs-Schleife für Projekt {ProjektId} endete durch einen Fehler außerhalb der abgesicherten Behandlungspfade; der Watchdog belebt den Host über den durable stand wieder. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
        }
        finally
        {
            try
            {
                // Auch der Abschluss-/Cleanup-Pfad des Schleifenendes ist einzeln gekapselt:
                // Ein Fehler in einem Teilschritt darf weder die übrigen Teilschritte noch den
                // verbindlichen Schleifenabschluss (_loopEnded) gefährden — und er darf den
                // ursprünglichen Endzustand niemals lautlos maskieren.
                var lifecycleTeardownHandled = _watchdogAbortRequested || _pluginSwitchTerminationRequested || _controlledCompletionRequested;
                if (!lifecycleTeardownHandled && (_session is not null || _sessionKey is not null || HasUnprovenTeardowns))
                {
                    // Jeder andere Schleifenendeweg (insbesondere der defense-in-depth-Fang eines
                    // schwerwiegenden Fehlers, aber auch ein Abbruch außerhalb der speziellen
                    // Lebenszyklusübergänge) verwendet denselben evidenzgebundenen Teardown. Erst
                    // danach darf die Registry diesen Host als beendet betrachten und ersetzen.
                    await RunErrorCleanupStepAsync(
                        "teardown-at-loop-end",
                        async () => await EnsureReliableTeardownForHostEndAsync(applicationCt, "beim Schleifenende").ConfigureAwait(false)).ConfigureAwait(false);
                }

                if (_watchdogAbortRequested && !_pluginSwitchTerminationRequested)
                {
                    // Der Watchdog-Abbruch ist ein echter Lebenszyklusübergang: Die aktive Session
                    // wird nicht dem Zufall eines späteren Registry-Ersatzes überlassen, sondern
                    // hier explizit beendet. Solange Prozessende oder Tokenwiderruf unbewiesen
                    // sind, endet dieser Host bewusst nicht — dadurch kann die Registry keinen
                    // parallel wirkenden Ersatzhost erzeugen. Der Zustand bleibt über
                    // LastUnhandledError sichtbar und zählt in der Kontinuitätseskalation.
                    await RunErrorCleanupStepAsync(
                        "teardown-after-watchdog-abort",
                        async () => await EnsureReliableTeardownForHostEndAsync(applicationCt, "nach dem Watchdog-Abbruch").ConfigureAwait(false)).ConfigureAwait(false);
                }

                if (_pluginSwitchTerminationRequested)
                {
                    // Variante B: kein Drain, keine Sessionroot-Löschung und keine Bindungslöschung —
                    // die durable Arbeit wird mit Unsicherheitsvermerk wieder vorgehalten; die
                    // Fortsetzung entscheidet sich erst bei der Wiederaufnahme unter der dann
                    // wirksamen Plugin-Auswahl.
                    await RunErrorCleanupStepAsync("pluginswitch-reset-at-loopend", async () => await PerformPluginSwitchTerminationResetAsync().ConfigureAwait(false)).ConfigureAwait(false);
                }

                if (_controlledCompletionRequested)
                {
                    OrchestrationSessionTeardownEvidence? completionTeardownEvidence = null;
                    var teardownDone = await RunErrorCleanupStepAsync(
                        "teardown-at-controlled-completion",
                        async () => completionTeardownEvidence = await EnsureReliableTeardownForHostEndAsync(applicationCt, "für den kontrollierten Abschluss").ConfigureAwait(false)).ConfigureAwait(false);
                    var completionPersisted = false;
                    if (teardownDone && completionTeardownEvidence?.IsReliable == true)
                    {
                        // Ein transienter Persistenzfehler des Abschlussübergangs ist kein
                        // Endzustand: Der Host wiederholt ihn im Prozess mit demselben Backoff-
                        // Grundrhythmus statt erst auf einen Anwendungsneustart zu warten. Nur
                        // der Anwendungsabbruch darf diese Nachfrist unterbrechen; der persistente
                        // Completing-Zustand bleibt dann bewusst erhalten.
                        while (!completionPersisted && !applicationCt.IsCancellationRequested)
                        {
                            completionPersisted = await CompleteControlledCompletionAsync().ConfigureAwait(false);
                            if (completionPersisted)
                                break;
                            try
                            {
                                await Task.Delay(_minimumErrorBackoff, applicationCt).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) when (applicationCt.IsCancellationRequested)
                            {
                                break;
                            }
                        }

                        // Die Endmeldung 'session-controlled-completion' ist seit der atomaren
                        // Schreibweise Teil des durable Abschlussübergangs selbst
                        // (CompleteControlledCompletionAsync) und wird hier nicht mehr separat
                        // nachträglich geschrieben.
                    }
                    else
                    {
                        _logger.LogError("Der kontrollierte Orchestrierungsabschluss für Projekt {ProjektId} konnte den Session-Teardown nicht nachweisbar vollständig ausführen; der persistente Abschlusszustand bleibt offen und es werden keine Sessiondaten gelöscht.", _projectId);
                    }

                    if (completionPersisted)
                    {
                        DeleteSessionRootAfterControlledCompletion();
                    }
                }
            }
            catch (Exception ex)
            {
                // Letzte Absicherung des Schleifenendes: Der Endzustand bleibt sichtbar
                // eskaliert, statt einen etwaigen früheren Zustand lautlos zu maskieren.
                _lastUnhandledError ??= "Der Abschluss der Orchestrierungs-Schleife ist fehlgeschlagen: " + OrchestrationSecretRedactor.Redact(ex.Message);
                _logger.LogError("Der Abschluss der Orchestrierungs-Schleife für Projekt {ProjektId} ist fehlgeschlagen. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
            }
            finally
            {
                _loopEnded.TrySetResult();
            }
        }
    }

    /// <summary>Führt einen einzelnen Cleanup-Teilschritt des Fehlerbehandlungs-/Abschlusspfads
    /// nicht-werfend aus: Ein Fehlschlag wird protokolliert und als eskalierter Dauerfehler
    /// sichtbar, niemals jedoch an die Schleife weitergereicht — der angekündigte kontrollierte
    /// Neustart bzw. Abschluss wird dadurch tatsächlich erreicht. Der testseitige
    /// Fehler-Injektionshook (Produktivcode setzt ihn niemals) lässt den Teilschritt vor dem
    /// eigentlichen Aufruf gezielt fehlschlagen.</summary>
    /// <returns><see langword="true"/>, wenn der Teilschritt ohne Fehler ausgeführt wurde.</returns>
    private async Task<bool> RunErrorCleanupStepAsync(string stepName, Func<Task> step)
    {
        try
        {
            if (_cleanupFailureHook is not null)
                await _cleanupFailureHook(stepName).ConfigureAwait(false);
            await step().ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError("Der Fehlerbehandlungs-Teilschritt '{Schritt}' für Projekt {ProjektId} ist fehlgeschlagen; die Schleife wird dennoch kontrolliert fortgesetzt. Fehler: {Fehler}", stepName, _projectId, DescribeExceptionSecretFree(ex));
            _lastUnhandledError = "Fehler im Fehlerbehandlungspfad (" + stepName + "): " + OrchestrationSecretRedactor.Redact(ex.Message);
            return false;
        }
    }

    /// <summary>Stellt vor dem endgültigen Ende eines Hosts den vollständigen Teardown-Nachweis
    /// her. Der erste Teardown ist bereits zeitlich gekappt; ist sein Nachweis unvollständig,
    /// wird er hier mit kurzem Abstand nachträglich geprüft bzw. der idempotente Tokenwiderruf
    /// erneut versucht. Die Methode endet bewusst erst bei reliablem Nachweis oder beim
    /// Anwendungsabbruch: Solange sie läuft, ist dieser Host weiterhin lebendig registriert und
    /// die Registry kann keinen parallel wirkenden Ersatzhost erzeugen — das ist die hostinterne
    /// Quarantäne für unbewiesene Alt-Agenten.</summary>
    private async Task<OrchestrationSessionTeardownEvidence> EnsureReliableTeardownForHostEndAsync(CancellationToken applicationCt, string context)
    {
        var evidence = await TeardownSessionAsync().ConfigureAwait(false);
        while (!evidence.IsReliable)
        {
            applicationCt.ThrowIfCancellationRequested();
            _lastUnhandledError = "Der vorherige Agent ist nicht nachweisbar vollständig beendet ("
                + (evidence.Failure ?? "Teardown-Nachweis unvollständig")
                + "); der Host bleibt bis zum vollständigen Nachweis in der Beendigungs-Quarantäne.";
            _currentActivity = "Wartet auf den vollständigen Beendigungsnachweis des vorherigen Agenten";
            _logger.LogWarning("Der vollständige Teardown-Nachweis der Orchestrierungs-Session für Projekt {ProjektId} steht {Kontext} noch aus: {Fehler}", _projectId, context, evidence.Failure ?? "unbekannt");
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), applicationCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (applicationCt.IsCancellationRequested)
            {
                throw;
            }

            var retried = await RetryTeardownEvidenceCoreAsync(applicationCt).ConfigureAwait(false);
            evidence = retried ?? PruneAndAggregatePendingTeardownEvidence();
        }

        return evidence;
    }

    private async Task DeliverPendingEventsAsync(CancellationToken ct)
    {
        if (await ShouldSkipSessionStartForControlledCompletionAsync(ct).ConfigureAwait(false))
            return;

        if (await ShouldSkipSessionStartForDisabledOrUngovernedProjectAsync(ct).ConfigureAwait(false))
            return;

        if (await ShouldSkipSessionStartForPausedProjectAsync(ct).ConfigureAwait(false))
            return;

        await EnsureSessionAsync(ct).ConfigureAwait(false);
        while (!ct.IsCancellationRequested)
        {
            var preparation = await PrepareNextDeliveryAsync(ct).ConfigureAwait(false);
            if (preparation.UserPromptDelivered || preparation.RetryPreparation)
                continue;
            if (preparation.BatchId is null)
                break;

            await DeliverBatchAsync(preparation.BatchId.Value, preparation.Events!, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Phase 1 der Zustellung: persistenten Abschlusszustand prüfen. Wenn der
    /// kontrollierte Abschluss bereits eingeleitet ist und keine früher zugestellte Verarbeitung
    /// mehr offen ist, darf keine neue Agentensession nur zum sofortigen Beenden gestartet werden.</summary>
    private async Task<bool> ShouldSkipSessionStartForControlledCompletionAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var completing = await db.Projects.AsNoTracking()
            .Where(x => x.Id == _projectId)
            .Select(x => x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (!completing)
            return false;

        _controlledCompletionRequested = true;
        var hasInflightWork = await db.ProjectOrchestrationEvents.AsNoTracking()
            .AnyAsync(x => x.ProjectId == _projectId
                && (x.Status == ProjectOrchestrationEventStatus.Delivered
                    || x.Status == ProjectOrchestrationEventStatus.Processing
                    || (x.Status == ProjectOrchestrationEventStatus.Pending
                        && x.ProcessingError == ProjectOrchestrationEventStore.RedeliveryUncertaintyMarker)), ct).ConfigureAwait(false);
        return _session is null && !hasInflightWork;
    }

    /// <summary>Phase 1b der Zustellung: projektbezogenen Schalter und DF-4-Regelwerk prüfen.
    /// Ohne Aktivierung oder wirksames anwenderhoheitliches Regelwerk darf keine Agentensession
    /// nur deshalb gestartet werden, weil durable Ereignisse vorliegen. Ausnahme bleibt ein
    /// durable vorgehaltener Benutzer-Zwischenprompt als ausdrückliche Anwenderaktion.</summary>
    private async Task<bool> ShouldSkipSessionStartForDisabledOrUngovernedProjectAsync(CancellationToken ct)
    {
        if (_session is not null)
        {
            // Die Session existiert bereits; es gibt nichts mehr zu „starten". Ob Ereignisse
            // zugestellt werden, entscheidet die Batch-Prüfung in Phase 2 je Zustellrunde.
            return false;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
        var enabled = await db.Projects.AsNoTracking()
            .Where(x => x.Id == _projectId)
            .Select(x => x.SmartOrchestrationEnabled)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var hasRulebook = enabled && await projectService.HasEffectiveOrchestrationRulebookAsync(_projectId, ct).ConfigureAwait(false);
        if (enabled && hasRulebook)
            return false;

        // Neben vorgehaltenen (Pending) zählen auch unterbrochene (Processing) Zwischenprompts:
        // Ein Prozessneustart mitten in der Prompt-Zustellung hinterlässt den durable Stand als
        // „in Verarbeitung"; der Sessionstart stellt ihn mit Unsicherheitsvermerk wieder zurück
        // und liefert ihn erneut zu — gerade dieser Neustart-Fall darf durch den Schalter nicht
        // verklemmt werden, weil der Prompt eine ausdrückliche Anwenderaktion ist.
        var hasPendingUserPrompt = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
            .AnyAsync(x => x.ProjectId == _projectId
                && (x.Status == ProjectOrchestrationUserPromptStatus.Pending
                    || x.Status == ProjectOrchestrationUserPromptStatus.Processing), ct).ConfigureAwait(false);
        if (hasPendingUserPrompt)
            return false;

        if (enabled)
        {
            _currentActivity = "Orchestrierungsregelwerk fehlt";
            _lastUnhandledError = ProjectOrchestrationService.MissingRulebookMessage;
        }
        else
        {
            _currentActivity = "Smarte Orchestrierung deaktiviert";
        }

        return true;
    }

    /// <summary>Phase 1c der Zustellung: aktive projektbezogene Pause bereits vor jedem
    /// Sessionstart berücksichtigen. Die Pause ist damit auch im zentralen Fehlerfall wirksam:
    /// Ein nicht startbarer Agent erzeugt bei pausiertem Projekt keine weiteren automatischen
    /// Startversuche. Bereits existierende Sessions werden nicht zerstört; der kontrollierte
    /// Abschluss darf dagegen auch während einer Pause die zuvor zugestellte Restverarbeitung
    /// beenden. Die Zwischenprompt-Ausnahme des deaktivierten Projekt-Schalters wird hier nicht
    /// verändert — sie wird ausschließlich in Phase 1b entschieden.</summary>
    private async Task<bool> ShouldSkipSessionStartForPausedProjectAsync(CancellationToken ct)
    {
        if (_session is not null)
        {
            // Eine bereits etablierte Session wird nicht allein wegen der Pause abgebrochen;
            // neue Zustellungen entscheidet weiterhin Phase 2 je Zustellrunde.
            return false;
        }

        using var scope = _scopeFactory.CreateScope();
        var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
        var completing = await projectService.GetTransitionStateAsync(_projectId, ct).ConfigureAwait(false) == ProjectOrchestrationTransitionState.Completing;
        if (completing)
            return false;
        if (!await projectService.IsPausedAsync(_projectId, ct).ConfigureAwait(false))
            return false;

        _currentActivity = "Pausiert";
        return true;
    }

    /// <summary>Phase 2 der Zustellung: Pause/FIFO-Reihenfolge prüfen und höchstens einen
    /// Ereignis-Batch durable vorbereiten. Benutzer-Zwischenprompts haben vor einem neuen Batch
    /// Vorrang; ihre Zustellung ist dann bereits abgeschlossen und die äußere Schleife beginnt
    /// erneut, damit die Reihenfolge nach jedem quittierten Turn erneut bewertet wird.</summary>
    private async Task<(bool UserPromptDelivered, bool RetryPreparation, Guid? BatchId, IReadOnlyList<ProjectOrchestrationEvent>? Events)> PrepareNextDeliveryAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
        var completing = await projectService.GetTransitionStateAsync(_projectId, ct).ConfigureAwait(false) == ProjectOrchestrationTransitionState.Completing;
        if (completing)
            _controlledCompletionRequested = true;
        var paused = await projectService.IsPausedAsync(_projectId, ct).ConfigureAwait(false);
        if (paused && !completing)
        {
            // Die Pause unterbindet neue Orchestrierungsschritte — ausdrücklich auch die
            // Zustellung neuer Benutzer-Zwischenprompts. Vorgehaltene und neue Ereignisse/Prompts
            // bleiben durable gespeichert und werden nach dem Pausenende verarbeitet.
            _currentActivity = "Pausiert";
            return (false, false, null, null);
        }

        if (!completing && await TryDeliverNextUserPromptAsync(ct).ConfigureAwait(false))
        {
            // FIFO der Benutzerprompts hat Vorrang vor einem weiteren neuen Ereignis-Batch.
            // Ein während eines Turns eingehender Prompt erreicht diesen Punkt erst nach dessen
            // quittiertem Ende; dadurch bleibt die Zustellung streng turn-sequenziert.
            return (true, false, null, null);
        }

        // Projektbezogener Schalter: Bei deaktivierter smarter Orchestrierung werden keine
        // Ereignisse gebündelt oder zugestellt — weder neue noch durable vorgehaltene (die
        // Batchbildung ist die einzige Zustellquelle, damit greift die Prüfung hier vollständig,
        // auch für Wiederzustellungen mit ungeklärtem Verarbeitungsstand). Die Ereignisse bleiben
        // durable erhalten und werden nach der Reaktivierung sequenzgetreu fortgesetzt; das
        // Pausieren ist Normalzustand und wird bewusst nicht als Ablehnung im Audit vermerkt.
        // Benutzer-Zwischenprompts sind davon ausgenommen (ausdrückliche Anwenderaktionen,
        // bereits oberhalb behandelt); ein bereits laufender Turn wird niemals unterbrochen.
        if (!await projectService.IsSmartOrchestrationEnabledAsync(_projectId, ct).ConfigureAwait(false))
        {
            _currentActivity = "Smarte Orchestrierung deaktiviert";
            // Keine Revokation während des kontrollierten Abschlusses: Dort beendet die Session
            // ihre Restverarbeitung und endet ohnehin vollständig — ein vorzeitiger Teardown
            // würde die evidenzgebundene Abschlusslogik nur konkurrierend unterbrechen.
            if (!completing && await RevokeGovernedSessionContractIfNeededAsync(ct).ConfigureAwait(false))
            {
                NotifyEventsAvailable();
            }

            return (false, false, null, null);
        }

        // DF-4 je Zustellrunde frisch: Ein Bestandsprojekt kann bereits aktiviert gewesen sein,
        // bevor das Regelwerk Pflicht wurde, oder das Regelwerk kann nachträglich entfernt worden
        // sein. Dann bleibt die Arbeit durable vorgehalten; es gibt bewusst keine implizite
        // Ereignis-Verhaltenspolitik und keine stille Weiterverarbeitung.
        if (!await projectService.HasEffectiveOrchestrationRulebookAsync(_projectId, ct).ConfigureAwait(false))
        {
            _currentActivity = "Orchestrierungsregelwerk fehlt";
            _lastUnhandledError = ProjectOrchestrationService.MissingRulebookMessage;
            if (!completing && await RevokeGovernedSessionContractIfNeededAsync(ct).ConfigureAwait(false))
            {
                NotifyEventsAvailable();
            }

            return (false, false, null, null);
        }

        // Der behebbare DF-4-Konfigurationsbefund ist mit der wirksamen Regelwerkslage behebt:
        // Er wird hier — nicht erst beim nächsten quittierten Fachschritt — aus dem sichtbaren
        // Fehlerstand entfernt, damit er bei leerer Queue nicht als bereits gelöster „Fehler"
        // fortbesteht. Andere Fehlerstände bleiben von dieser gezielten Auflösung unberührt.
        if (string.Equals(_lastUnhandledError, ProjectOrchestrationService.MissingRulebookMessage, StringComparison.Ordinal))
        {
            _lastUnhandledError = null;
        }

        // Regelwerks-Revokation im laufenden Betrieb: Ein geänderter Regelwerktext kann einer
        // bereits laufenden Session nicht nachträglich zuverlässig entzogen werden — ihr
        // Gesprächskontext trägt den alten Stand persistent. Der kontrollierte turn-sichere
        // Neustart (dieser Vorbereitungspunkt liegt garantiert außerhalb eines Turns) versetzt
        // die Verarbeitung in eine frische Konversation mit dem wirksamen Stand; die alte
        // Konversation wird dank des modus-/regelwerkgebundenen Fingerabdrucks niemals per
        // session/load wieder aufgenommen. Der Vergleich nutzt denselben zusammengesetzten
        // Regelwerktext, der auch beim Sessionstart verankert wird.
        if (_session is not null && !_sessionIsUserPromptOnly && !completing)
        {
            var promptService = scope.ServiceProvider.GetRequiredService<OrchestrationPromptService>();
            var currentGlobalPrompt = await promptService.GetAsync(ct).ConfigureAwait(false);
            var currentProjectPrompt = await projectService.GetOrchestrationPromptAsync(_projectId, ct).ConfigureAwait(false);
            var currentRulebook = OrchestrationPromptComposer.BuildOrchestrationRulebook(currentGlobalPrompt, currentProjectPrompt);
            if (!string.Equals(currentRulebook, _sessionOrchestrationRulebook ?? string.Empty, StringComparison.Ordinal))
            {
                _currentActivity = "Startet Session wegen geändertem Orchestrierungsregelwerk kontrolliert neu";
                var endedSessionKey = _sessionKey;
                await RevokePersistedSessionFingerprintAsync().ConfigureAwait(false);
                var evidence = await TeardownSessionAsync().ConfigureAwait(false);
                if (!evidence.IsReliable)
                {
                    throw new InvalidOperationException(
                        "Die Orchestrierungs-Session konnte für den Regelwerkwechsel nicht nachweisbar vollständig beendet werden ("
                        + (evidence.Failure ?? "Teardown-Nachweis unvollständig")
                        + "). Ein paralleler Ersatzstart wird zurückgehalten.");
                }

                await RecordLifecycleAuditAsync("session-rulebook-changed-restart", null, endedSessionKey).ConfigureAwait(false);
                _logger.LogInformation("Die Orchestrierungs-Session für Projekt {ProjektId} wird wegen einer Regelwerkänderung kontrolliert neu aufgebaut, damit der frühere Vertragskontext nicht fortwirkt.", _projectId);
                NotifyEventsAvailable();
                return (false, false, null, null);
            }
        }

        if (await RestartUserPromptOnlySessionForGovernedEventWorkIfNeededAsync(ct).ConfigureAwait(false))
        {
            // Der Moduswechsel prompt-only → regelwerkverankert ist ein echter Sessionübergang:
            // Das Profil eines bereits gestarteten Agenten lässt sich nachträglich nicht
            // verlässlich umschreiben. Der alte Agent wurde daher evidenzgebunden beendet; der
            // sofort erneute Weckruf startet dieselbe durable Arbeit im nächsten Schleifenlauf
            // unter einer frischen, regelwerkverankerten Session fort. Es wird keine durable
            // Ereigniszeile verworfen oder zusätzlich zugestellt.
            NotifyEventsAvailable();
            return (false, false, null, null);
        }

        var store = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationEventStore>();
        if (!await WaitForEventBatchCollectionWindowIfNeededAsync(store, completing, ct).ConfigureAwait(false))
        {
            // Eine Weckung unterbrach das Sammelfenster vor dessen Ablauf. Die äußere
            // Zustellschleife beginnt die vollständige Vorbereitung sofort erneut — damit
            // behält ein inzwischen eingetroffener Benutzer-Zwischenprompt seinen Vorrang.
            // Die Deadline selbst wird dadurch nicht verlängert: Sie wird bei jeder Bewertung
            // erneut vom durable Aufnahmezeitpunkt des ältesten Pending-Ereignisses abgeleitet.
            return (false, true, null, null);
        }

        // Die Fensterentscheidung ist atomar in die Batchbildungstransaktion eingebettet: Ein
        // Ereignis, dessen durable Aufnahme in die Lücke zwischen der vorgelagerten
        // Fensterbewertung und diesem Aufruf fällt, umgeht das Sammelfenster damit nicht mehr.
        var creation = await store.CreateDeliveryBatchWithCollectionWindowAsync(
            _projectId,
            ProjectOrchestrationEventStore.MaximumBatchEvents,
            ProjectOrchestrationEventStore.MaximumBatchNormalizedPayloadUtf8Bytes,
            _eventBatchCollectionWindow,
            ct,
            recoveryOnly: completing).ConfigureAwait(false);
        if (creation.WithheldByCollectionWindow)
        {
            // Die Batchbildung wurde unterdrückt, weil das älteste frische Ereignis noch im
            // Sammelfenster liegt. Die erneute vollständige Bewertung trifft das durable
            // Ereignis jetzt nachweisbar im Pending-Stand an und wartet die verbleibende,
            // am Aufnahmezeitpunkt verankerte Fensterdauer, statt in den ungebundenen
            // Leerlauftakt zu fallen — ein Busy-Spin entsteht nicht, weil genau dieses
            // Warten den Schleifendurchlauf bis zum Deadline-Ende blockiert.
            return (false, true, null, null);
        }

        return (false, false, creation.BatchId, creation.Events);
    }

    /// <summary>Wartet vor der Batchbildung frischer Ereignisse höchstens bis zum festen,
    /// nicht gleitenden Ende des Sammelfensters. Die Deadline leitet sich ausschließlich vom
    /// durable Aufnahmezeitpunkt des ältesten Pending-Ereignisses ab — ein später eintreffendes
    /// Ereignis startet das Fenster niemals erneut. Das Warten ist weck- und abbruchempfindlich:
    /// Jede Rückkehr aus dem Warten — ob durch Weckung oder Zeitablauf — führt zunächst zu einer
    /// erneuten vollständigen Bewertung (insbesondere der vorrangigen Zwischenprompt-FIFO). Erst
    /// diese erneute Bewertung stellt fest, dass die durable verankerte Deadline überschritten ist,
    /// und gibt die Batchbildung frei; dadurch kann selbst ein unmittelbar am Fensterende
    /// eingehender Zwischenprompt nicht hinter den Batch fallen.</summary>
    /// <returns><see langword="true"/>, wenn die Deadline bereits überschritten ist oder kein
    /// Warten erforderlich ist; <see langword="false"/>, wenn eine erneute vollständige Bewertung
    /// erforderlich ist.</returns>
    private async Task<bool> WaitForEventBatchCollectionWindowIfNeededAsync(
        ProjectOrchestrationEventStore store,
        bool recoveryOnly,
        CancellationToken ct)
    {
        if (recoveryOnly || _eventBatchCollectionWindow <= TimeSpan.Zero)
        {
            return true;
        }

        var snapshot = await store.GetPendingBatchingSnapshotAsync(_projectId, recoveryOnly: false, ct).ConfigureAwait(false);
        if (snapshot is null || snapshot.Count >= ProjectOrchestrationEventStore.MaximumBatchEvents)
        {
            // Ohne Pending-Stand gibt es nichts zu sammeln; ein bereits voller Batch muss nicht
            // künstlich zurückgehalten werden, weil ohnehin ein Folgebatch entstehen würde.
            return true;
        }

        var remaining = snapshot.OldestIngestedUtc.Add(_eventBatchCollectionWindow) - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            // Alter Backlog (Recovery, Pause, Neustart, Watchdog-Rescan) hat sein zeitliches
            // Sammelfenster bereits hinter sich und wird ohne künstliche Zusatzverzögerung verarbeitet.
            return true;
        }

        _currentActivity = "Sammelt Ereignisse für gemeinsame Zustellung";
        await _wake.WaitAsync(remaining, ct).ConfigureAwait(false);
        return false;
    }

    /// <summary>Revidiert den Vertragskontext einer laufenden regelwerkverankerten Session, wenn
    /// das Projekt nicht mehr regelwerkgesteuert ist (deaktiviert oder ohne wirksames Regelwerk).
    /// Die alte Konversation trägt das Regelwerk und die Ereignisbehandlungs-Hoheit persistent in
    /// ihren User-Turns und kann sie nicht zurücknehmen; sie wird daher kontrolliert und
    /// evidenzgebunden beendet. Eine spätere Zwischenprompt-Session startet frisch im
    /// eingeschränkten Modus — die alte Konversation wird dank des modus-/regelwerkgebundenen
    /// Fingerabdrucks niemals per <c>session/load</c> wieder aufgenommen. Der Aufrufpunkt liegt
    /// in der Zustellvorbereitung garantiert außerhalb eines Turns; die durable Arbeit bleibt
    /// unverändert vorgehalten.</summary>
    /// <returns><see langword="true"/>, wenn eine Session beendet wurde.</returns>
    private async Task<bool> RevokeGovernedSessionContractIfNeededAsync(CancellationToken ct)
    {
        if (_session is null || _sessionIsUserPromptOnly)
            return false;

        _currentActivity = "Beendet regelwerkverankerte Session nach dem Verlust der Steuerungsgrundlage";
        var endedSessionKey = _sessionKey;
        await RevokePersistedSessionFingerprintAsync().ConfigureAwait(false);
        var evidence = await TeardownSessionAsync().ConfigureAwait(false);
        if (!evidence.IsReliable)
        {
            throw new InvalidOperationException(
                "Die regelwerkverankerte Session konnte nach dem Verlust der Steuerungsgrundlage nicht nachweisbar vollständig beendet werden ("
                + (evidence.Failure ?? "Teardown-Nachweis unvollständig")
                + "). Ein paralleler Ersatzstart wird zurückgehalten.");
        }

        await RecordLifecycleAuditAsync("session-contract-revoked", null, endedSessionKey).ConfigureAwait(false);
        _logger.LogInformation("Die regelwerkverankerte Orchestrierungs-Session für Projekt {ProjektId} wurde kontrolliert beendet, weil das Projekt nicht mehr regelwerkgesteuert ist; der frühere Vertragskontext wirkt nicht fort.", _projectId);
        return true;
    }

    /// <summary>Invalidiert den persistierten Modus-/Regelwerk-Fingerabdruck der Sessionbindung
    /// monoton, bevor eine regelwerkverankerte Session revoziert oder regelwerkbedingt neu
    /// aufgebaut wird. Der reine Inhaltshash des Regelwerks wäre nicht monoton: Würde nach einer
    /// Revokation exakt dasselbe Regelwerk wieder eingetragen, ergäbe der Fingerabdruck exakt
    /// denselben Wert — <c>session/load</c> nähme die alte, revozierte Konversation inklusive
    /// ihres gesamten akkumulierten (potenziell injizierten) Kontexts wieder auf. Der Tombstone
    /// ist eine je Revokation frische Zufallsnonce in einem Wertebereich, der mit berechneten
    /// Fingerabdrücken (<c>governed-sha256:</c>/<c>prompt-only</c>) niemals kollidiert: Die alte
    /// Konversation ist damit unabhängig vom künftigen Regelwerktext unwiederbringlich
    /// ausgeschlossen, die Revokation ist in der Datenhaltung sichtbar, und die Wirkung ist
    /// absturzsicher, weil die Invalidierung <em>vor</em> dem Teardown durable geschrieben wird
    /// (ein Absturz danach kann die Aufnahme der alten Konversation nicht mehr freigeben). Der
    /// nächste regelwerkverankerte Sessionstart überschreibt den Tombstone beim Binden der neuen
    /// Session mit dem dann wirksamen Fingerabdruck. Ein Schreibfehler wird nicht verschluckt:
    /// Er tritt als regularer Schleifenfehler auf und der Revokationsversuch wird erneut
    /// unternommen, statt nicht-monoton fortzufahren.</summary>
    private async Task RevokePersistedSessionFingerprintAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var project = await db.Projects.FindAsync([_projectId], CancellationToken.None).ConfigureAwait(false);
        if (project is null)
            return;
        project.OrchestrationSessionFingerprint = "revoked-nonce:" + Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Beendet eine ausschließlich für Benutzer-Zwischenprompts gestartete Session
    /// kontrolliert, sobald dieselbe Projektinstallation wieder regelwerkgesteuerte Ereignisarbeit
    /// ausführen soll. Der Übergang ist kein in-place-Profilupdate: Backend-Profil, Initialprompt
    /// und Batch-Verankerung einer Session sind bewusst ein konsistenter Snapshot. Nur nach
    /// nachweisbarem Ende des Alt-Agenten darf der Ersatzstart erfolgen; andernfalls wird der
    /// normale evidenz-gegate Fehler-/Wiederholungspfad ausgelöst statt parallel zu arbeiten.</summary>
    /// <returns><see langword="true"/>, wenn ein Übergangsteardown ausgeführt wurde und die
    /// Zustellung im nächsten Schleifenlauf unter einer frischen Session neu bewertet werden muss.</returns>
    private async Task<bool> RestartUserPromptOnlySessionForGovernedEventWorkIfNeededAsync(CancellationToken ct)
    {
        if (_session is null || !_sessionIsUserPromptOnly)
            return false;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var hasEventWork = await db.ProjectOrchestrationEvents.AsNoTracking()
            .AnyAsync(x => x.ProjectId == _projectId
                && (x.Status == ProjectOrchestrationEventStatus.Pending
                    || x.Status == ProjectOrchestrationEventStatus.Delivered
                    || x.Status == ProjectOrchestrationEventStatus.Processing), ct).ConfigureAwait(false);
        if (!hasEventWork)
            return false;

        _currentActivity = "Beendet Zwischenprompt-Session für den regelwerkverankerten Neustart";
        var endedSessionKey = _sessionKey;
        var evidence = await TeardownSessionAsync().ConfigureAwait(false);
        if (!evidence.IsReliable)
        {
            throw new InvalidOperationException(
                "Die Zwischenprompt-Session konnte für den regelwerkverankerten Neustart nicht nachweisbar vollständig beendet werden ("
                + (evidence.Failure ?? "Teardown-Nachweis unvollständig")
                + "). Ein paralleler Ersatzstart wird zurückgehalten.");
        }

        await RecordLifecycleAuditAsync("session-rulebook-transition-restart", null, endedSessionKey).ConfigureAwait(false);
        _logger.LogInformation("Die Zwischenprompt-Session für Projekt {ProjektId} wurde für den Übergang in die regelwerkverankerte Ereignisverarbeitung kontrolliert beendet.", _projectId);
        return true;
    }

    /// <summary>Markiert einen erfolgreich quittierten fachlichen Verarbeitungsschritt. Erst
    /// dieser Fortschritt löscht den sichtbaren Fehlerzustand und das Watchdog-Fehlergedächtnis —
    /// nicht erst das vollständige Leeren einer großen oder kontinuierlich nachlaufenden Queue.</summary>
    private void MarkDeliverySucceeded()
    {
        Interlocked.Exchange(ref _consecutiveFailures, 0);
        Interlocked.Exchange(ref _consecutiveIdenticalFailures, 0);
        _lastErrorSignature = null;
        _lastUnhandledError = null;
        Interlocked.Exchange(ref _watchdogAbortCount, 0);
    }

    /// <summary>Escalating durable error text of the identical-failure escalation (Issue #604):
    /// repetition count, technical cause and concrete remediation. The pollution evidence names the
    /// exact session-internal PATH entries, so the user can remove precisely those entries — the
    /// application itself never rewrites the user registry.</summary>
    private static string BuildEscalatedDurableErrorText(string redactedError, int identicalCount, OrchestrationPathPollutionReport pollution)
    {
        // Der Text ist bewusst auf die technischen Details und die Abhilfe beschränkt: Die
        // handlungsleitende Rahmung (Wiederholungszähler, eskalierender Takt, Selbstheilungszusage)
        // ist Aufgabe der darstellenden Schicht — siehe Orch_ErrorEscalatedFormat in der
        // Projektansicht. Eine doppelte Rahmung in beiden Schichten ergäbe einen redundanten,
        // schwer lesbaren Meldungstext.
        var text = "Deterministischer Dauerfehler nach " + identicalCount + " identischen Fehlschlägen in Folge. "
            + "Ursache: " + redactedError;
        if (pollution.PersistedUserEntries.Count > 0)
        {
            text += " Erkannte PATH-Verschmutzung der persistenten Benutzerumgebung (Isolationsbruch des Devin-Updaters): "
                + string.Join("; ", pollution.PersistedUserEntries)
                + ". Abhilfe: Den aktuellen Wert von HKCU\\Environment\\Path sichern, nur die Einträge entfernen, die in ein orchestration-sessions-Verzeichnis zeigen (die echte Devin-Installation muss bestehen bleiben), anschließend die Anwendung vollständig neu starten und die native devin.exe in den Devin-Einstellungen explizit konfigurieren.";
        }
        else if (pollution.ProcessEntries.Count > 0)
        {
            text += " Der laufende Anwendungsprozess hat session-interne PATH-Einträge geerbt ("
                + string.Join("; ", pollution.ProcessEntries)
                + "). Abhilfe: Die persistente Benutzerumgebung ist bereits sauber oder wurde es inzwischen — ein vollständiger Neustart der Anwendung ist erforderlich, weil ein laufender Prozess seine Umgebung nicht nachträglich aus der Registry aktualisiert; zusätzlich die native devin.exe in den Devin-Einstellungen explizit konfigurieren.";
        }
        else
        {
            text += " Abhilfe: Die genannte Ursache beheben; bei Mehrdeutigkeiten der Executable-Auflösung die reale native devin.exe in den Devin-Einstellungen explizit konfigurieren.";
        }
        return text;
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
            while (true)
            {
                var queued = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .Where(x => x.ProjectId == _projectId && x.Status == ProjectOrchestrationUserPromptStatus.Pending)
                    .OrderBy(x => x.CreatedUtc)
                    .ThenBy(x => x.Id)
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false);
                if (queued is null)
                    return false;

                // Der Übergang Pending → Processing ist bewusst ein atomarer, statusbedingter
                // Datenbank-UPDATE-Befehl. Nur so ist der Wettlauf mit der Pending-only-Löschung
                // eindeutig: Gewinnt die Löschung zuerst, betrifft dieses UPDATE keine Zeile und es
                // wird niemals eine Zustellung begonnen; gewinnt der Host zuerst, ist der Datensatz
                // für die Löschung bereits sichtbar nicht mehr Pending. Ein zuvor gelesener,
                // zwischenzeitlich gelöschter EF-Trackingdatensatz darf hier nicht erneut gespeichert
                // und dadurch scheinbar zustellbar werden. Nach einem verlorenen Claim wird die FIFO
                // sofort erneut gelesen, damit kein Ereignis-Batch einen dahinter wartenden Prompt
                // nur wegen des gelöschten Kopfelements überholt.
                var startedUtc = DateTimeOffset.UtcNow;
                var claimed = await db.ProjectOrchestrationUserPrompts
                    .Where(x => x.Id == queued.Id && x.ProjectId == _projectId && x.Status == ProjectOrchestrationUserPromptStatus.Pending)
                    .ExecuteUpdateAsync(x => x
                        .SetProperty(p => p.Status, ProjectOrchestrationUserPromptStatus.Processing)
                        .SetProperty(p => p.AttemptCount, p => p.AttemptCount + 1)
                        .SetProperty(p => p.StartedUtc, startedUtc)
                        .SetProperty(p => p.CompletedUtc, (DateTimeOffset?)null)
                        .SetProperty(p => p.DeliveryError, (string?)null)
                        .SetProperty(p => p.SessionId, sessionKey), ct)
                    .ConfigureAwait(false);
                if (claimed != 1)
                    continue;

                // Erst nach dem erfolgreichen Claim wird der durable Versuchszähler erneut
                // gelesen; die atomare SQL-Erhöhung vermeidet eine veraltete Arbeitskopie.
                attemptCount = await db.ProjectOrchestrationUserPrompts.AsNoTracking()
                    .Where(x => x.Id == queued.Id)
                    .Select(x => x.AttemptCount)
                    .SingleAsync(ct)
                    .ConfigureAwait(false);
                promptId = queued.Id;
                promptText = queued.PromptText;
                break;
            }
        }

        try
        {
            _currentActivity = "Verarbeitet Zwischenprompt des Anwenders";
            var redelivery = attemptCount > 1;
            var prompt = OrchestrationPromptComposer.BuildUserPrompt(promptText, redelivery);
            var transcriptTurnId = NewTranscriptTurnId();
            if (redelivery)
            {
                // Anwenderlesbarer Recovery-Vermerk getrennt vom maschinellen Zustellprompt: Der
                // eigentliche Prompt enthält dieselbe Warnung für den Agenten, wäre für die
                // Anwenderin aber ohne diese kuratierte Einordnung nicht verständlich.
                await RecordTranscriptAsync(
                    "system",
                    "Wiederherstellung: Dieser Zwischenprompt wird erneut zugestellt, weil der vorherige Versuch nicht eindeutig quittiert wurde. Der Agent wurde angewiesen, vor verändernden Aktionen den bereits erreichten Stand zu prüfen. Sie müssen den Prompt nicht erneut senden.",
                    null,
                    sessionKey,
                    transcriptTurnId).ConfigureAwait(false);
            }
            // Die Nutzerkarte ist über die durable Prompt-Identität idempotent: Wird derselbe
            // Zwischenprompt nach einem nicht quittierten Versuch erneut zugestellt, entsteht
            // keine sichtbare Duplikatzeile — der Transportversuch ist kein neuer Anwenderbeitrag.
            await RecordTranscriptAsync("user", promptText, null, sessionKey, transcriptTurnId, "userprompt:" + promptId.ToString("N")).ConfigureAwait(false);
            await SendPromptWithTurnTimeoutAsync(session, prompt, ct, transcriptTurnId).ConfigureAwait(false);
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
            MarkDeliverySucceeded();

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
        var prompt = OrchestrationPromptComposer.BuildBatchPrompt(
            events,
            recoveryHint,
            orchestrationRulebook: _sessionOrchestrationRulebook);
        _mcpServer.OpenDeliveryBatch(sessionKey, batchId);
        try
        {
            // Die Batchbildung hat die Ereignisse bereits als zugestellt markiert. Erst der
            // quittierte Prompt-Frame (Antwort am Turn-Ende) lässt diesen Zustand bestehen:
            // schlägt die Zustellung fehl oder bleibt die Quittierung aus, werden die Ereignisse
            // wieder vorgehalten — „zugestellt" ist damit eindeutig der quittierte Frame.
            _currentActivity = $"Verarbeitet Orchestrierungsbatch ({events.Count} Ereignis{(events.Count == 1 ? string.Empty : "se")})";
            var transcriptTurnId = NewTranscriptTurnId();
            if (recoveryHint)
            {
                // Anwenderlesbarer Unsicherheitsvermerk: Er benennt ehrlich, dass ein früherer
                // Verarbeitungsstand nicht eindeutig quittiert war, und erklärt zugleich die
                // automatische Schutzmaßnahme (Bestandsprüfung vor mutierenden Aktionen).
                await RecordTranscriptAsync(
                    "system",
                    "Wiederherstellung: Dieser Ereignisbatch wird erneut zugestellt, weil ein früherer Zustell- oder Verarbeitungsversuch nicht eindeutig quittiert wurde. Möglicherweise wurden bereits Teile verarbeitet; der Agent wurde deshalb angewiesen, vor verändernden Aktionen den aktuellen Stand zu prüfen. Sie müssen nichts manuell wiederholen.",
                    batchId,
                    sessionKey,
                    transcriptTurnId).ConfigureAwait(false);
            }
            // Der maschinelle Zustellprompt bleibt ausschließlich Transportvertrag gegenüber dem
            // Agenten. Im anwenderseitigen Verlauf wird derselbe Batch ab Schritt 13 als kuratierte
            // Ereigniskarten persistiert: fachlich vollständig referenzierbar, aber ohne interne
            // Prompt-Grenzen, Steueranweisungen oder im Payload etwaig mitgeführte Geheimnisse.
            await RecordEventTranscriptsAsync(events, batchId, sessionKey, transcriptTurnId).ConfigureAwait(false);
            await SendPromptWithTurnTimeoutAsync(session, prompt, ct, transcriptTurnId).ConfigureAwait(false);
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
            MarkDeliverySucceeded();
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

    /// <summary>Sendet einen Prompt und wartet höchstens die verbindliche Turn-Frist auf das
    /// quittierte Turn-Ende. Die Frist hängt nicht an kooperativer Cancellation des Agenten:
    /// Überschreitet der Turn die Frist, kehrt die Methode ohne seine Rückkehr mit einer
    /// <see cref="OrchestrationTurnTimeoutException"/> — die Zustellung gilt als nicht quittiert,
    /// die Session wird im Fehlerpfad entsorgt (das Prozessende beendet den hängenden Turn als
    /// Nebeneffekt) und die Folgezustellungen bleiben niemals unbegrenzt blockiert. Die
    /// verwaiste Turn-Task wird in jedem Verlassensweg zuverlässig fehlerbeobachtet (kein
    /// unobserved exception); sie besitzt keinen eigenen Zugriff auf den durable Stand, weil
    /// sämtliche Persistenz im Host-Flow nach dem erfolgreichen await liegt.</summary>
    private async Task SendPromptWithTurnTimeoutAsync(IOrchestrationAgentSession session, string prompt, CancellationToken ct, string? transcriptTurnId = null)
    {
        Interlocked.Exchange(ref _turnStartedUtcTicks, DateTimeOffset.UtcNow.Ticks);
        Interlocked.Exchange(ref _turnStartedTimestamp, Stopwatch.GetTimestamp());
        var effectiveTranscriptTurnId = transcriptTurnId ?? NewTranscriptTurnId();
        BeginTranscriptTurn(effectiveTranscriptTurnId);
        CancellationTokenSource? turnCancellation = null;
        CancellationTokenSource? livePersistenceCancellation = null;
        Task? sendTask = null;
        Task? livePersistenceTask = null;
        try
        {
            turnCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            turnCancellation.CancelAfter(_turnTimeout);
            livePersistenceCancellation = new CancellationTokenSource();
            sendTask = session.SendPromptAndWaitTurnEndAsync(prompt, turnCancellation.Token);
            livePersistenceTask = PersistAgentUpdatesContinuouslyAsync(session, livePersistenceCancellation.Token);
            try
            {
                await sendTask.WaitAsync(_turnTimeout, ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await TryCancelActiveTurnAfterTimeoutAsync(session).ConfigureAwait(false);
                ObserveAbandonedTurnTask(sendTask);
                throw CreateTurnTimeoutException();
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && turnCancellation.IsCancellationRequested)
            {
                // Die kooperative Token-Kappung startet geringfügig vor der harten WaitAsync-Frist
                // und gewinnt bei einem kooperativen Backend regelmäßig das Rennen. Das ist dennoch
                // derselbe fachliche Timeout und wird deshalb auf den spezialisierten Timeout-Typ
                // normalisiert statt als generischer Zustellfehler durchzufallen.
                await TryCancelActiveTurnAfterTimeoutAsync(session).ConfigureAwait(false);
                ObserveAbandonedTurnTask(sendTask);
                throw CreateTurnTimeoutException();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Auch eine bereits faulted abgeschlossene Turn-Task muss hier beobachtet werden:
                // Gewinnt die äußere Cancellation das WaitAsync-Rennen, wurde ihre Ausnahme nicht
                // notwendigerweise gelesen. Die Continuation läuft in diesem Fall synchron.
                ObserveAbandonedTurnTask(sendTask);
                throw;
            }
        }
        finally
        {
            if (livePersistenceCancellation is not null)
            {
                livePersistenceCancellation.Cancel();
                if (livePersistenceTask is not null)
                    await livePersistenceTask.ConfigureAwait(false);
                livePersistenceCancellation.Dispose();
            }

            try
            {
                // Der finale Drain bleibt bewusst im selben Turn-Wrapper: Dadurch hängt die
                // fachliche Quittierung weiterhin daran, dass der bis dahin beobachtete Verlauf
                // durable ist, aber bereits während des Turns sichtbare Teilkarten wurden längst
                // an derselben persistenten Zeile fortgeschrieben.
                await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
            }
            finally
            {
                EndTranscriptTurn();
            }

            if (turnCancellation is not null)
                ReleaseCancellationSourceAfterTaskCompletion(sendTask, turnCancellation);
            Interlocked.Exchange(ref _turnStartedUtcTicks, 0L);
            Interlocked.Exchange(ref _turnStartedTimestamp, 0L);
        }
    }

    private OrchestrationTurnTimeoutException CreateTurnTimeoutException()
        => new($"Der Agenten-Turn überschritt die verbindliche Frist von {_turnTimeout.TotalMinutes:0.##} Minuten ohne quittiertes Turn-Ende; die Zustellung gilt als nicht quittiert und die Session wird kontrolliert neu aufgebaut.");

    /// <summary>Protokollkorrekte beste-effort-Vorstufe des Turn-Teardowns: Der Agent erhält
    /// <c>session/cancel</c> mit einem eigenen kurzen Budget — unabhängig davon, dass das
    /// eigentliche Turn-Token bereits ausgelöst ist. Ein Zustell- oder Implementierungsfehler
    /// dieser Notification darf den evidenzsicheren Session-Teardown niemals verzögern oder
    /// ersetzen; er wird nur diagnostisch festgehalten.</summary>
    private async Task TryCancelActiveTurnAfterTimeoutAsync(IOrchestrationAgentSession session)
    {
        try
        {
            using var cancelTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await session.CancelActiveTurnAsync(cancelTimeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Die protokollkorrekte Turn-Abbruchnotification für Projekt {ProjektId} konnte nicht zugestellt werden; der evidenzsichere Session-Teardown folgt dennoch. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
        }
    }

    /// <summary>Gibt eine Timeout-CTS erst frei, wenn die zugehörige asynchrone Arbeit beendet
    /// ist. Ein Backend darf das übergebene Token auch verzögert registrieren; die frühere
    /// using-Entsorgung bei noch verwaister Arbeit könnte solche späten Registrierungen mit einer
    /// <see cref="ObjectDisposedException"/> statt kontrollierter Cancellation brechen. Dieselbe
    /// Abschlussbeobachtung liest eine etwaige Fault-Ausnahme zuverlässig mit.</summary>
    private static void ReleaseCancellationSourceAfterTaskCompletion(Task? task, CancellationTokenSource cancellationSource)
    {
        if (task is null || task.IsCompleted)
        {
            if (task is not null)
                _ = task.Exception;
            cancellationSource.Dispose();
            return;
        }

        _ = task.ContinueWith(
            static (completed, state) =>
            {
                _ = completed.Exception;
                ((CancellationTokenSource)state!).Dispose();
            },
            cancellationSource,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>Beobachtet eine nach Turn-Timeout oder Abbruch verwaiste Turn-Task zuverlässig,
    /// damit ihr späteres Fehlschlagen (z. B. durch die Session-Entsorgung) niemals als
    /// unobserved exception endet.</summary>
    private void ObserveAbandonedTurnTask(Task sendTask)
    {
        _ = sendTask.ContinueWith(
            static (faulted, _) => { _ = faulted.Exception; },
            null,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static string NewTranscriptTurnId() => "turn-" + Guid.NewGuid().ToString("N");

    /// <summary>Beginnt den durable korrelierbaren Verlaufskontext eines Agenten-Turns. Die Id ist
    /// bewusst keine fachliche Agenten- oder Werkzeugkorrelation, sondern eine hostseitig vergebene
    /// stabile Gruppierung genau dieses Zustell-/Antwortrahmens.</summary>
    private void BeginTranscriptTurn(string turnId)
    {
        var buffer = new ProjectOrchestrationTranscriptTurnBuffer(turnId);
        lock (_transcriptTurnsSync)
        {
            _transcriptTurnBuffers.Add(buffer);
            _activeTranscriptTurn = buffer;
        }
    }

    /// <summary>Beendet den aktiven turngebundenen Aufnahmekontext erst nach dem finalen Drain.
    /// Bereits geöffnete Textgruppen werden dabei fachlich geschlossen; ihre durable Zeile bleibt
    /// unverändert dieselbe und wird nicht kopiert.</summary>
    private void EndTranscriptTurn()
    {
        lock (_transcriptTurnsSync)
        {
            if (_activeTranscriptTurn is not null)
            {
                _activeTranscriptTurn.CloseOpenGroups();
                _activeTranscriptTurn = null;
            }
        }
    }

    /// <summary>Best-effort-Hintergrundentnahme während eines laufenden Turns. Fehler werden nicht
    /// verschluckt: Sie bleiben im Puffer wiederholbar und werden zusätzlich protokolliert; der
    /// finale Drain am Turn-Ende übernimmt denselben Bestand erneut und macht einen dauerhaften
    /// Persistenzfehler an der Zustellung sichtbar.</summary>
    private async Task PersistAgentUpdatesContinuouslyAsync(IOrchestrationAgentSession session, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Die laufende Transkriptpersistenz für Projekt {ProjektId} ist fehlgeschlagen und wird mit dem unveränderten Puffer erneut versucht. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
            }

            try
            {
                await Task.Delay(LiveTranscriptPersistenceInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>Persistiert neu eingetroffene ACP-Updates durable in konsolidierter Form. Der
    /// destruktive Drain des Backends wird zuerst in einen turngebundenen Puffer übernommen; erst
    /// nach erfolgreichem SaveChanges gilt dieser Teilbestand als persistent. Dadurch können die
    /// Schreibversuche während des Turns wiederholt werden, ohne bei einem Fehler Fragmente zu
    /// verlieren oder bereits geschriebene Texte erneut anzuhängen.</summary>
    private async Task PersistAgentUpdatesAsync(IOrchestrationAgentSession session)
    {
        var drained = session.DrainUpdates();
        List<ProjectOrchestrationTranscriptTurnBuffer> buffers;
        lock (_transcriptTurnsSync)
        {
            if (drained.Count > 0)
            {
                // Verspätete Nachläufer nach dem formalen Turn-Ende gehören fachlich weiterhin zum
                // zuletzt aktiven Turn. Sie werden dort als neue Gruppe persistiert statt ohne
                // Turnbezug oder fälschlich in einem bereits folgenden Turn zu landen.
                var target = _activeTranscriptTurn ?? _transcriptTurnBuffers.LastOrDefault();
                if (target is null)
                {
                    target = new ProjectOrchestrationTranscriptTurnBuffer(null);
                    _transcriptTurnBuffers.Add(target);
                }

                target.AddUpdates(drained);
            }

            buffers = _transcriptTurnBuffers.Where(x => x.HasPendingUpdates).ToList();
        }

        if (buffers.Count == 0)
            return;

        await _transcriptPersistenceGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            foreach (var buffer in buffers)
            {
                while (true)
                {
                    var snapshot = buffer.CreateWriteSnapshot();
                    if (snapshot is null)
                        break;

                    snapshot.ProcessUpdates();
                    if (snapshot.HasChanges)
                        await PersistTranscriptSnapshotAsync(snapshot).ConfigureAwait(false);
                    buffer.CommitWrite(snapshot);
                }
            }

            lock (_transcriptTurnsSync)
            {
                _transcriptTurnBuffers.RemoveAll(x => !ReferenceEquals(x, _activeTranscriptTurn) && !x.HasPendingUpdates);
            }
        }
        finally
        {
            _transcriptPersistenceGate.Release();
        }
    }

    /// <summary>Schreibt eine Arbeitskopie konsolidierter Zeilen in genau einer SaveChanges-Einheit.
    /// Neue Zeilen erhalten eine projektbezogene, streng anwachsende Sequence; bereits durable
    /// Zeilen werden an derselben Id fortgeschrieben und behalten dadurch ihre stabile Position im
    /// Verlauf.</summary>
    private async Task PersistTranscriptSnapshotAsync(ProjectOrchestrationTranscriptTurnBuffer.WriteSnapshot snapshot)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var maxSequence = await db.ProjectOrchestrationTranscriptEntries
            .Where(x => x.ProjectId == _projectId)
            .Select(x => x.Sequence)
            .MaxAsync(CancellationToken.None)
            .ConfigureAwait(false);
        var nextSequence = (maxSequence ?? 0L) + 1L;
        foreach (var row in snapshot.MutationsInFirstUseOrder)
        {
            if (row.Persisted)
            {
                var existing = await db.ProjectOrchestrationTranscriptEntries
                    .FirstOrDefaultAsync(x => x.ProjectId == _projectId && x.Id == row.RowId, CancellationToken.None)
                    .ConfigureAwait(false);
                if (existing is null)
                {
                    throw new InvalidOperationException($"Die durable konsolidierte Transkriptzeile {row.RowId:N} ist nicht mehr vorhanden; die Fortschreibung wird nicht an einer Ersatzzeile erfunden.");
                }

                existing.Text = row.Text;
                continue;
            }

            row.Sequence ??= nextSequence++;
            db.ProjectOrchestrationTranscriptEntries.Add(new ProjectOrchestrationTranscriptEntry
            {
                Id = row.RowId,
                ProjectId = _projectId,
                EntryType = row.EntryType,
                Text = row.Text,
                SessionId = row.SessionId ?? _sessionKey,
                TimestampUtc = row.TimestampUtc,
                TurnId = snapshot.TurnId,
                Sequence = row.Sequence,
                GroupId = row.GroupId,
                CorrelationId = row.CorrelationId,
            });
        }

        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        snapshot.MarkPersistedRows();
    }

    /// <summary>Schreibt einen orchestrierungsseitigen Verlaufseintrag (Initial-, Batch- oder
    /// Fehlerabschnitt) durable. Der Text wurde zuvor durch die Composer/Mapper-Verantwortlichen
    /// kuratiert; Tokenmaterial wird hier niemals ergänzt. Trägt der Eintrag eine fachliche
    /// Korrelationsidentität (z. B. die durable Zwischenprompt-Id), ist das Schreiben idempotent:
    /// Eine bereits durable vorhandene Zeile derselben fachlichen Identität wird nicht erneut
    /// angelegt, damit Transport-Wiederholungen niemals als sichtbare Duplikate erscheinen. Die
    /// Prüfung-vor-dem-Schreiben läuft innerhalb der hostweiten Schreibserialisierung
    /// (<see cref="_transcriptPersistenceGate"/>); der Host ist die einzige Schreibquelle dieser
    /// Zeilen je Projekt.</summary>
    private async Task RecordTranscriptAsync(string entryType, string text, Guid? batchId, string? sessionId, string? turnId = null, string? correlationId = null)
    {
        await _transcriptPersistenceGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            if (correlationId is not null
                && await db.ProjectOrchestrationTranscriptEntries
                    .AnyAsync(x => x.ProjectId == _projectId && x.EntryType == entryType && x.CorrelationId == correlationId, CancellationToken.None)
                    .ConfigureAwait(false))
            {
                return;
            }

            var maxSequence = await db.ProjectOrchestrationTranscriptEntries
                .Where(x => x.ProjectId == _projectId)
                .Select(x => x.Sequence)
                .MaxAsync(CancellationToken.None)
                .ConfigureAwait(false);
            db.ProjectOrchestrationTranscriptEntries.Add(new ProjectOrchestrationTranscriptEntry
            {
                ProjectId = _projectId,
                EntryType = entryType,
                Text = text,
                SessionId = sessionId ?? _sessionKey,
                BatchId = batchId,
                TimestampUtc = DateTimeOffset.UtcNow,
                TurnId = turnId,
                Sequence = (maxSequence ?? 0L) + 1L,
                CorrelationId = correlationId,
            });
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _transcriptPersistenceGate.Release();
        }
    }

    /// <summary>Schreibt die nutzerseitigen kuratierten Ereigniszeilen eines zugestellten Batches
    /// in einer einzigen durable Einheit. Jedes Ereignis erhält eine eigene Zeile und seine
    /// EventKey-Korrelation; der gemeinsame Batch bleibt zusätzlich über BatchId und Gruppenmarke
    /// nachvollziehbar. Der technische Prompttext wird hier bewusst nicht persistiert. Das
    /// Schreiben ist über die fachliche Ereignisidentität (der durable, projektweit eindeutige
    /// EventKey als CorrelationId) idempotent: Wird derselbe fachliche Ereignisbestand nach einem
    /// nicht quittierten Zustellversuch erneut vorgehalten — auch unter einer neuen BatchId, weil
    /// die Rückstellung die Batchzuordnung löst — entsteht keine sichtbare Duplikatkarte. Die
    /// BatchId ist hierfür bewusst nicht die Dedupe-Identität, denn sie ist reine
    /// Transportgruppierung und wechselt bei jeder Wiederzustellung. Die Prüfung-vor-dem-Schreiben
    /// läuft innerhalb der hostweiten Schreibserialisierung (<see cref="_transcriptPersistenceGate"/>);
    /// der Host ist die einzige Schreibquelle dieser Zeilen je Projekt. Bereits durable Zeilen
    /// bleiben unverändert an ihrer stabilen Verlaufsposition — sie werden weder verschoben noch
    /// dem neueren Batch umgruppiert.</summary>
    private async Task RecordEventTranscriptsAsync(IReadOnlyList<ProjectOrchestrationEvent> events, Guid batchId, string? sessionId, string turnId)
    {
        await _transcriptPersistenceGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var eventKeys = events.Select(x => x.EventKey).Distinct(StringComparer.Ordinal).ToArray();
            var alreadyPersistedKeys = (await db.ProjectOrchestrationTranscriptEntries
                .Where(x => x.ProjectId == _projectId
                    && x.EntryType == "event"
                    && x.CorrelationId != null
                    && eventKeys.Contains(x.CorrelationId))
                .Select(x => x.CorrelationId)
                .ToListAsync(CancellationToken.None)
                .ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal);
            var maxSequence = await db.ProjectOrchestrationTranscriptEntries
                .Where(x => x.ProjectId == _projectId)
                .Select(x => x.Sequence)
                .MaxAsync(CancellationToken.None)
                .ConfigureAwait(false);
            var nextSequence = (maxSequence ?? 0L) + 1L;
            var writtenUtc = DateTimeOffset.UtcNow;
            var groupId = "batch:" + batchId.ToString("N");
            foreach (var orchestrationEvent in events)
            {
                if (!alreadyPersistedKeys.Add(orchestrationEvent.EventKey))
                    continue;

                db.ProjectOrchestrationTranscriptEntries.Add(new ProjectOrchestrationTranscriptEntry
                {
                    ProjectId = _projectId,
                    EntryType = "event",
                    Text = ProjectOrchestrationEventTranscriptCurator.Curate(orchestrationEvent),
                    SessionId = sessionId ?? _sessionKey,
                    BatchId = batchId,
                    TimestampUtc = writtenUtc,
                    TurnId = turnId,
                    Sequence = nextSequence++,
                    GroupId = groupId,
                    CorrelationId = orchestrationEvent.EventKey,
                });
            }

            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _transcriptPersistenceGate.Release();
        }
    }

    /// <summary>Harte Serienbedingung jedes Ersatzstarts: Solange auch nur ein früherer Agent
    /// dieses Projekts ohne nachgewiesenes Prozessbaumende oder ohne widerrufenen MCP-Zugang
    /// existiert, wird noch vor der Backend-Erzeugung abgebrochen. Der Fehler wird dadurch wie
    /// jeder Sessionfehler sichtbar und mit Backoff erneut geprüft; entscheidend ist, dass niemals
    /// ein zweiter logischer Agent parallel auf dieselbe Session-Historie/dasselbe Projekt wirkt.</summary>
    private async Task EnsureTeardownEvidenceAllowsNewSessionAsync(CancellationToken ct)
    {
        if (!HasUnprovenTeardowns)
            return;

        var evidence = await RetryTeardownEvidenceCoreAsync(ct).ConfigureAwait(false)
            ?? PruneAndAggregatePendingTeardownEvidence();
        if (evidence.IsReliable)
            return;

        throw new InvalidOperationException("Der vorherige Orchestrierungs-Agent ist nicht nachweisbar vollständig beendet ("
            + (evidence.Failure ?? "Teardown-Nachweis unvollständig")
            + "); ein neuer Agent wird für dieses Projekt erst nach dem vollständigen Prozess- und Token-Nachweis gestartet.");
    }

    /// <summary>Führt einen einzelnen Schritt der Session-Etablierung unter derselben harten
    /// Zeitkappe wie ein Turn aus. Die kooperative Kappung und die harte Warte-Frist werden wie
    /// beim Turn eindeutig normalisiert; zusätzlich führt der Schritt einen monotonen Heartbeat,
    /// den der Watchdog auch dann erkennt, wenn der Schritt weder kooperativ noch rechtzeitig
    /// zurückkehrt.</summary>
    private async Task<T> RunSessionEstablishmentStepAsync<T>(string stepName, Func<CancellationToken, Task<T>> step, CancellationToken ct, Func<T, ValueTask>? abandonedResultCleanup = null)
    {
        Interlocked.Exchange(ref _sessionEstablishmentStartedUtcTicks, DateTimeOffset.UtcNow.Ticks);
        Interlocked.Exchange(ref _sessionEstablishmentStartedTimestamp, Stopwatch.GetTimestamp());
        CancellationTokenSource? stepCancellation = null;
        Task<T>? stepTask = null;
        try
        {
            stepCancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stepCancellation.CancelAfter(_turnTimeout);
            stepTask = step(stepCancellation.Token);
            return await stepTask.WaitAsync(_turnTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            ObserveAbandonedEstablishmentStepTask(stepTask, abandonedResultCleanup);
            throw CreateSessionEstablishmentTimeoutException(stepName);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && stepCancellation?.IsCancellationRequested == true)
        {
            ObserveAbandonedEstablishmentStepTask(stepTask, abandonedResultCleanup);
            throw CreateSessionEstablishmentTimeoutException(stepName);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Symmetrisch zum Turn-Wrapper: Auch der äußere Abbruch (Watchdog, Pluginwechsel,
            // Shutdown) muss die verwaiste Schritt-Task nachräumen — ein nicht-kooperatives
            // Backend, das den Abbruch ignoriert und den Start später vollendet, darf niemals
            // einen unbeobachteten, nicht entsorgten Agentenprozess hinterlassen.
            ObserveAbandonedEstablishmentStepTask(stepTask, abandonedResultCleanup);
            throw;
        }
        finally
        {
            if (stepCancellation is not null)
                ReleaseCancellationSourceAfterTaskCompletion(stepTask, stepCancellation);
            Interlocked.Exchange(ref _sessionEstablishmentStartedUtcTicks, 0L);
            Interlocked.Exchange(ref _sessionEstablishmentStartedTimestamp, 0L);
        }
    }

    private OrchestrationSessionEstablishmentTimeoutException CreateSessionEstablishmentTimeoutException(string stepName)
        => new($"Die Session-Etablierung überschritt im Schritt '{stepName}' die verbindliche Frist von {_turnTimeout.TotalMinutes:0.##} Minuten; der Start wird kontrolliert als Sessionfehler behandelt.");

    /// <summary>Beobachtet einen nach der harten Etablierungskappe verwaisten Schritt. Kann der
    /// Schritt später doch noch eine Ressource zurückgeben (insbesondere eine bereits gestartete
    /// Agentensession aus <c>backend-start</c>), wird diese über den übergebenen Cleanup sofort
    /// wieder entsorgt; dadurch erzeugt die harte Zeitkappe keinen unbeobachteten Parallel-Agenten.</summary>
    private void ObserveAbandonedEstablishmentStepTask<T>(Task<T>? stepTask, Func<T, ValueTask>? abandonedResultCleanup)
    {
        if (stepTask is null)
            return;

        if (abandonedResultCleanup is null)
        {
            _ = stepTask.ContinueWith(
                static (faulted, _) => { _ = faulted.Exception; },
                null,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return;
        }

        // Solange die verwaiste Schritt-Task noch nicht abgeschlossen und ihr etwaiges
        // Ergebnis (insbesondere eine verspätet materialisierte Agentensession aus
        // backend-start) nicht nachgeräumt ist, gilt der Teardown-Nachweis dieses Hosts als
        // unvollständig: Ein Ersatzstart darf nicht auf vakuum-artige Weise („keine Session
        // bekannt") freigegeben werden, während der gekappte Start noch in der Luft hängt.
        Interlocked.Increment(ref _abandonedEstablishmentCleanupsInFlight);
        var observation = ObserveAbandonedCleanupCompletionAsync(stepTask, abandonedResultCleanup);
        _ = observation.ContinueWith(
            static (faulted, _) => { _ = faulted.Exception; },
            null,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task ObserveAbandonedCleanupCompletionAsync<T>(Task<T> stepTask, Func<T, ValueTask> abandonedResultCleanup)
    {
        try
        {
            T result;
            try
            {
                result = await stepTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Der verwaiste Schritt endete ohne verwertbares Ergebnis (Fehler oder Abbruch);
                // die Ausnahme ist mit diesem await zuverlässig beobachtet.
                return;
            }

            try
            {
                await abandonedResultCleanup(result).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug("Die Nachräumung eines verwaisten Session-Etablierungsergebnisses für Projekt {ProjektId} ist fehlgeschlagen. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
            }
        }
        finally
        {
            Interlocked.Decrement(ref _abandonedEstablishmentCleanupsInFlight);
        }
    }

    /// <summary>Nachräumung eines verspätet materialisierten <c>backend-start</c>-Ergebnisses:
    /// Die Session wird zunächst als reale, nicht-geheime Teardown-Referenz hinterlegt — erst
    /// damit ist der Prozessendenachweis ehrlich (kein vakuum-artiges „session == null"), und
    /// der idempotente Tokenwiderruf des Nachweis-/Reaper-Pfads erfasst denselben Sessionzugang
    /// erneut. Erst dann wird die Session entsorgt und der Prozessnachweis unmittelbar
    /// aktualisiert; die dynamische Nachprüfung des Referenzbestands übernimmt den Rest.</summary>
    private async ValueTask DisposeAbandonedBackendStartSessionAsync(IOrchestrationAgentSession abandonedSession, string sessionKey)
    {
        var reference = new PendingTeardownReference(abandonedSession, sessionKey);
        lock (_pendingTeardownReferencesSync)
        {
            _pendingTeardownReferences.Add(reference);
        }

        try
        {
            await abandonedSession.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            reference.ProcessError = OrchestrationSecretRedactor.Redact(ex.Message);
            _logger.LogDebug("Die Entsorgung der verspätet materialisierten Orchestrierungs-Session für Projekt {ProjektId} ist fehlgeschlagen. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
        }

        RefreshProcessProof(reference);
    }

    private async Task EnsureSessionAsync(CancellationToken ct)
    {
        if (_session is not null)
        {
            return;
        }

        await EnsureTeardownEvidenceAllowsNewSessionAsync(ct).ConfigureAwait(false);

        // Das Backend wird je Sessionstart über die Factory zur aktuell persistierten
        // Plugin-Auswahl aufgelöst — eine geänderte Auswahl wirkt damit ohne Anwendungsneustart.
        // Unbekannte Auswahlen lehnt die Factory fail-closed ab; der Fehler wird wie jeder
        // Sessionfehler als offener Dauerfehler sichtbar statt still auf ein anderes Plugin
        // oder den klassischen Modus zu fallen.
        var backend = await _backendFactory.CreateForCurrentSelectionAsync(ct).ConfigureAwait(false);

        string? persistedSessionId;
        string? persistedPluginId;
        string? persistedFingerprint;
        string globalPrompt;
        string projectPrompt;
        bool smartOrchestrationEnabled;
        bool hasEffectiveRulebook;
        using (var scope = _scopeFactory.CreateScope())
        {
            var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            var promptService = scope.ServiceProvider.GetRequiredService<OrchestrationPromptService>();
            (persistedSessionId, persistedPluginId, persistedFingerprint) = await projectService.GetSessionBindingWithFingerprintAsync(_projectId, ct).ConfigureAwait(false);
            globalPrompt = await promptService.GetAsync(ct).ConfigureAwait(false);
            projectPrompt = await projectService.GetOrchestrationPromptAsync(_projectId, ct).ConfigureAwait(false);
            smartOrchestrationEnabled = await projectService.IsSmartOrchestrationEnabledAsync(_projectId, ct).ConfigureAwait(false);
            hasEffectiveRulebook = await projectService.HasEffectiveOrchestrationRulebookAsync(_projectId, ct).ConfigureAwait(false);
        }

        _activePluginId = backend.PluginId;
        _boundSessionPluginId = persistedPluginId;

        var sessionKey = Guid.NewGuid().ToString("N");
        // Das übergebene Projektroot ist bewusst nur der gemeinsame Container. Erst nach der
        // fail-closed Backend-Auflösung wird der plugin-eigene Teilbaum bestimmt; dadurch kann
        // ein beim Pluginwechsel erhaltener Alt-Bestand niemals als fremdes nicht-leeres
        // Ziel-Layout scheitern oder gar übernommen werden.
        var pluginSessionRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(_sessionRootPath, backend.PluginId);
        if (string.Equals(backend.PluginId, AppSettingService.DefaultOrchestrationPluginId, StringComparison.Ordinal))
        {
            // Altbestände entstanden vor der plugin-spezifischen Isolation flach im Projektcontainer.
            // Sie werden genau einmal und nur vollständig in den Copilot-Teilbaum übernommen; ein
            // bestehender Zielbestand ist führend und wird niemals überschrieben. Mehrdeutige oder
            // nicht vollständig kopierbare Bestände bleiben liegen — der anschließende, nicht
            // ladbare Sessionstart geht dann den bereits vorhandenen kontrollierten Neuaufbauweg.
            var migration = OrchestrationLegacyCopilotSessionRootMigration.MigrateIfNeeded(_sessionRootPath, pluginSessionRoot);
            if (migration.Migrated)
            {
                _logger.LogInformation("Das flache Legacy-Copilot-Sessionroot für Projekt {ProjektId} wurde in den plugin-eigenen Teilbaum migriert.", _projectId);
                await RecordLifecycleAuditAsync("sessionroot-legacy-copilot-migrated", null, null).ConfigureAwait(false);
            }
            else if (!string.IsNullOrWhiteSpace(migration.Warning))
            {
                _logger.LogWarning("Legacy-Copilot-Sessionroot für Projekt {ProjektId}: {Warnung} (Status: {Status})", _projectId, migration.Warning, migration.Status);
                await RecordLifecycleAuditAsync("sessionroot-legacy-copilot-warning", migration.Status.ToString(), null).ConfigureAwait(false);
            }
        }

        // Der sessionbezogene Systemprompt ist ein Snapshot des beim Sessionstart gelesenen
        // Regelwerks. Dadurch verwenden Backend-Profil (AGENTS.md/Copilot-Agent), Initialprompt
        // und alle Batches derselben Session denselben wirksamen Regelstand. Im eingeschränkten
        // Zwischenprompt-Modus wird das Ereignisregelwerk bewusst nicht verankert: Es beschreibt
        // typischerweise gerade die in diesem Modus untersagte automatische Ereignisbehandlung.
        var userPromptOnlySession = !smartOrchestrationEnabled || !hasEffectiveRulebook;
        var orchestrationRulebook = userPromptOnlySession
            ? string.Empty
            : OrchestrationPromptComposer.BuildOrchestrationRulebook(globalPrompt, projectPrompt);
        _sessionOrchestrationRulebook = orchestrationRulebook;
        _sessionIsUserPromptOnly = userPromptOnlySession;
        // Modus-/regelwerkgebundener Fingerabdruck des Vertragskontexts dieser Session. Eine
        // geladene ACP-Konversation enthält alle früheren User-Turns einschließlich des alten
        // Initialprompts und des alten Regelwerks — sie kann veränderte oder entfernte Anweisungen
        // nicht zurücknehmen. Darum bindet dieser Fingerabdruck die Fortsetzbarkeit exakt an
        // denselben Vertragskontext: Im Zwischenprompt-Modus ist das allein der Modus selbst
        // (das Ereignisregelwerk wird dort bewusst nicht verankert), im regelwerkverankerten
        // Modus zusätzlich der Hash des wirksamen Regelwerktexts.
        var sessionFingerprint = userPromptOnlySession
            ? "prompt-only"
            : "governed-sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(orchestrationRulebook))).ToLowerInvariant();
        var launch = new OrchestrationAgentProcessLaunch(
            _projectId,
            userPromptOnlySession
                ? OrchestrationPromptComposer.BuildUserPromptOnlySystemPrompt()
                : OrchestrationPromptComposer.BuildSystemPrompt() + (string.IsNullOrWhiteSpace(orchestrationRulebook) ? string.Empty : "\n\n" + orchestrationRulebook),
            sessionKey,
            pluginSessionRoot,
            userPromptOnlySession);
        // Der sessionbezogene MCP-Schlüssel wird bereits vor backend-start im Host abgelegt:
        // Auch ein hart zeitgekappter, zunächst nicht zurückkehrender Start darf niemals einen
        // irgendwann dennoch registrierten Zugang ohne Teardown-Referenz hinterlassen. Die
        // Session-Referenz selbst folgt sofort nach der erfolgreichen Rückkehr, noch vor
        // load/new/Initialprompt; der einheitliche Teardownpfad besitzt dadurch in jedem
        // Etablierungsfehler Zugriff auf Prozess- und Token-Nachweise.
        _sessionKey = sessionKey;
        var session = await RunSessionEstablishmentStepAsync(
            "backend-start",
            stepCt => backend.StartAsync(launch, stepCt),
            ct,
            abandonedSession => DisposeAbandonedBackendStartSessionAsync(abandonedSession, sessionKey)).ConfigureAwait(false);
        _session = session;
        _sessionKey = sessionKey;
        _userToolingInventorySummary = backend is IOrchestrationUserToolingInventoryDiagnostics inventoryDiagnostics
            ? inventoryDiagnostics.UserToolingInventorySummary
            : null;

        var restarted = false;
        var rebuilt = false;
        try
        {
            // Plugin-Bindung: session/load ist nur zulässig, wenn die persistierte Bindung exakt
            // dem aktuell ausgewählten Plugin entspricht und nicht leer ist. Nach der Migration
            // bezeichnet eine leere Bindung den unbelegten Zustand ohne Session; eine nichtleere
            // Session mit leerer Bindung ist daher eine postmigratorische Datenintegritätsabweichung.
            // Jede Abweichung führt ohne Ladeversuch zum kontrollierten Neuaufbau unter dem
            // aktuellen Plugin — migrierte Altbestände sind durch den Backfill weiterhin ladbar.
            var effectiveBoundPluginId = string.IsNullOrWhiteSpace(persistedPluginId) ? null : persistedPluginId.Trim();
            var pluginBindingMatches = effectiveBoundPluginId is not null
                && string.Equals(effectiveBoundPluginId, backend.PluginId, StringComparison.Ordinal);
            // Vertragskontext-Bindung: session/load ist zusätzlich nur zulässig, wenn der
            // persistierte Modus-/Regelwerk-Fingerabdruck exakt dem aktuellen entspricht. Eine
            // Abweichung bedeutet, dass die alte Konversation einen anderen Vertragskontext
            // trägt (anderen Modus oder ein verändertes/entferntes Regelwerk) — sie würde dem
            // neuen Modus persistent widersprechen und eine Revokation vereiteln. Ein fehlender
            // Fingerabdruck bei vorhandener Session (Bestand vor der Fingerabdruck-Bindung)
            // gilt ebenfalls als Abweichung: Der Vertragskontext dieser Konversation ist
            // unbekannt und wird einmalig kontrolliert neu aufgebaut.
            var fingerprintMatches = !string.IsNullOrWhiteSpace(persistedFingerprint)
                && string.Equals(persistedFingerprint, sessionFingerprint, StringComparison.Ordinal);
            var loadable = !string.IsNullOrWhiteSpace(persistedSessionId) && pluginBindingMatches && fingerprintMatches;
            if (!string.IsNullOrWhiteSpace(persistedSessionId) && !pluginBindingMatches)
            {
                _logger.LogWarning("Die persistierte Orchestrierungs-Session {SessionId} für Projekt {ProjektId} ist an Plugin '{Gebunden}' gebunden, die aktuelle Auswahl ist '{Aktiv}'; kontrollierter Neuaufbau ohne session/load.", persistedSessionId, _projectId, effectiveBoundPluginId, backend.PluginId);
                await RecordLifecycleAuditAsync("session-plugin-mismatch", null, persistedSessionId).ConfigureAwait(false);
                rebuilt = true;
            }
            else if (!string.IsNullOrWhiteSpace(persistedSessionId) && !fingerprintMatches)
            {
                _logger.LogWarning("Die persistierte Orchestrierungs-Session {SessionId} für Projekt {ProjektId} wurde mit einem anderen Modus oder Regelwerk erzeugt (Fingerabdruck weicht ab); kontrollierter Neuaufbau ohne session/load, damit der frühere Vertragskontext nicht fortwirkt.", persistedSessionId, _projectId);
                await RecordLifecycleAuditAsync("session-fingerprint-mismatch", null, persistedSessionId).ConfigureAwait(false);
                rebuilt = true;
            }

            if (loadable)
            {
                try
                {
                    await RunSessionEstablishmentStepAsync(
                        "session-load",
                        async stepCt => { await session.LoadSessionAsync(persistedSessionId!, stepCt).ConfigureAwait(false); return true; },
                        ct).ConfigureAwait(false);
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
                    _logger.LogWarning("Die persistierte Orchestrierungs-Session {SessionId} für Projekt {ProjektId} ist nicht ladbar; kontrollierter Neuaufbau. Fehler: {Fehler}", persistedSessionId, _projectId, DescribeExceptionSecretFree(ex));
                    rebuilt = true;
                }
            }

            if (rebuilt || string.IsNullOrWhiteSpace(persistedSessionId))
            {
                var newSessionId = await RunSessionEstablishmentStepAsync(
                    "session-new",
                    stepCt => session.StartNewSessionAsync(stepCt),
                    ct).ConfigureAwait(false);
                using (var scope = _scopeFactory.CreateScope())
                {
                    var projectService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
                    await projectService.SetSessionIdAsync(_projectId, newSessionId, CancellationToken.None, pluginId: backend.PluginId, sessionFingerprint: sessionFingerprint).ConfigureAwait(false);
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
            // Ausnahme Zwischenprompt-Modus: Bei deaktiviertem projektbezogenem Schalter kann dieser
            // Start nur der Zwischenprompt-Ausnahme (oder dem kontrollierten Abschluss) entstammen —
            // die Neustart-/Neuaufbau-Anweisungen zur eigenständigen Ereignisrekonstruktion wären
            // dort gegenläufig zum Schalter. Der eingeschränkte Initialprompt richtet die Session
            // stattdessen verbindlich auf die Entgegennahme ausdrücklicher Benutzer-Zwischenprompts
            // aus; die deterministische Absicherung desselben Schutzzwecks liegt auf der MCP-Ebene
            // (Ereignisexposition ist für deaktivierte Projekte je Aufruf frisch gesperrt).
            var initialPrompt = OrchestrationPromptComposer.BuildInitialPrompt(
                restart: restarted && !rebuilt,
                rebuilt,
                globalPrompt,
                projectPrompt,
                userPromptOnly: userPromptOnlySession);
            var initialTurnId = NewTranscriptTurnId();
            // Der Initialprompt ist ein technischer Steuerungsvertrag gegenüber dem Agenten und
            // kann Regelwerk, interne Anweisungen sowie sehr große Textblöcke enthalten. Im Verlauf
            // bleibt deshalb nur der fachlich relevante Lifecycle-Umstand als kuratierter Hinweis
            // sichtbar; der unveränderte Prompt selbst wird weiterhin an den Agenten gesendet.
            var initialTranscriptText = rebuilt
                ? "Orchestrierungs-Session kontrolliert neu aufgebaut. Der durable Verarbeitungsstand wurde dem Agenten zur Fortsetzung übergeben."
                : restarted
                    ? "Orchestrierungs-Session wiederaufgenommen. Der durable Verarbeitungsstand wurde der geladenen Session zur Fortsetzung übergeben."
                    : userPromptOnlySession
                        ? "Orchestrierungs-Session für ausdrückliche Zwischenprompts gestartet."
                        : "Orchestrierungs-Session gestartet.";
            await RecordTranscriptAsync("system", initialTranscriptText, null, sessionKey, initialTurnId).ConfigureAwait(false);
            await SendPromptWithTurnTimeoutAsync(session, initialPrompt, ct, initialTurnId).ConfigureAwait(false);
            await PersistAgentUpdatesAsync(session).ConfigureAwait(false);
        }
        catch
        {
            // Keine separater Startfehler-Sonderweg mehr: Die Session wurde unmittelbar nach
            // backend-start bereits in _session/_sessionKey hinterlegt. Der Ausnahmepfad der
            // äußeren Schleife führt deshalb denselben referenzbasierten, evidenzgebundenen
            // Teardown aus wie jeder spätere Sessionfehler. Ein lokaler Entsorgungsversuch hier
            // würde Prozess/Token zwar ebenfalls beenden können, aber gerade nicht dieselbe
            // verbindliche Nachweis- und Quarantäneregel erzeugen.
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
            project.OrchestrationSessionFingerprint = null;
            // Die Endmeldung des kontrollierten Abschlusses ist Teil desselben durable Übergangs
            // und wird deshalb atomar in derselben Transaktion geschrieben: Ein separater
            // nachträglicher Audit-Schreibversuch hinterließe ein unüberbrückbares Fenster, in dem
            // der Abschluss bereits als vollzogen sichtbar ist, seine verbindliche Endmeldung aber
            // noch fehlt — bei einem Anwendungsende in diesem Fenster ginge sie unwiederbringlich
            // verloren, weil der bereits abgeschlossene Übergang nicht erneut behandelt wird.
            var canonical = await db.GitRepositories.AsNoTracking()
                .Where(x => x.ProjectId == _projectId && x.Active)
                .Select(x => x.CanonicalAddress ?? x.RepositoryUrl)
                .FirstOrDefaultAsync().ConfigureAwait(false) ?? "unbekannt";
            db.ProjectOrchestrationAuditEntries.Add(new ProjectOrchestrationAuditEntry
            {
                ProjectId = _projectId,
                CanonicalRepositoryAddress = canonical,
                SessionId = _sessionKey,
                ToolName = "orchestration_session",
                Outcome = "session-controlled-completion",
                CorrelationId = Guid.NewGuid().ToString("N"),
                TimestampUtc = DateTimeOffset.UtcNow,
            });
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
            _logger.LogError("Der kontrollierte Orchestrierungsabschluss für Projekt {ProjektId} konnte nicht persistent abgeschlossen werden. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
            return false;
        }
    }

    /// <summary>Entfernt die sessionbezogenen Daten nach dem durable abgeschlossenen kontrollierten
    /// Session-Ende — ausschließlich den plugin-eigenen Teilbaum der tatsächlich beendeten Session.
    /// Pluginfremde Teilbäume desselben Projektcontainers (z. B. ein beim Pluginwechsel bewusst
    /// erhaltener Devin-Bestand unterhalb von <c>plugins/devin-acp</c>) gehören nicht zum
    /// Lebenszyklus der beendeten Session und bleiben unangetastet; bei unklarer Plugin-Zuordnung
    /// wird sicherheitshalber gar nichts gelöscht. Der durable projektbezogene Ereignis- und
    /// Verarbeitungsstand in der Anwendungsdatenbank ist davon bewusst unabhängig; er bleibt für
    /// einen späteren Neustart oder Moduswechsel erhalten. Das Löschen ist best effort, weil die
    /// periodische Retention ein verwaist gebliebenes Verzeichnis spätestens nach sieben Tagen erzwingt.</summary>
    private void DeleteSessionRootAfterControlledCompletion()
    {
        var endedPluginId = _boundSessionPluginId;
        if (string.IsNullOrWhiteSpace(endedPluginId))
        {
            _logger.LogWarning("Die Plugin-Zuordnung der kontrolliert beendeten Orchestrierungs-Session für Projekt {ProjektId} ist unklar; es werden sicherheitshalber keine Sessiondaten gelöscht — die periodische Retention bleibt das Sicherheitsnetz.", _projectId);
            return;
        }

        string pluginSessionRoot;
        try
        {
            pluginSessionRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(_sessionRootPath, endedPluginId);
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning("Die Plugin-Bindung '{PluginId}' der kontrolliert beendeten Orchestrierungs-Session für Projekt {ProjektId} ist nicht pfadsicher; es werden keine Sessiondaten gelöscht. Fehler: {Fehler}", endedPluginId, _projectId, DescribeExceptionSecretFree(ex));
            return;
        }

        try
        {
            if (Directory.Exists(pluginSessionRoot))
            {
                Directory.Delete(pluginSessionRoot, recursive: true);
                _logger.LogInformation("Die Sessiondaten der kontrolliert beendeten Orchestrierung für Projekt {ProjektId} wurden entfernt (Plugin-Teilbaum '{PluginId}').", _projectId, endedPluginId);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Die Sessiondaten der kontrolliert beendeten Orchestrierung für Projekt {ProjektId} konnten nicht sofort entfernt werden; die periodische Retention versucht es erneut. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
        }
    }

    /// <summary>Endliches internes Timeout der Session-Entsorgung innerhalb des Teardowns. Der
    /// Teardown ist eine sicherheitskritische Teilstrecke von Pluginwechsel und erzwungener
    /// Beendigung und darf deshalb niemals unbegrenzt in einer einzelnen Dispose- oder
    /// Datenbankoperation hängen; bei Überschreitung gilt der Nachweis als nicht erbracht
    /// (fail-closed), der nachträgliche Retry-/Reaper-Nachweis bleibt möglich.</summary>
    private static readonly TimeSpan SessionDisposeTimeout = TimeSpan.FromSeconds(12);

    /// <summary>Die wirksame harte Zeitkappe der Session-Entsorgung dieses Hosts (produktiv
    /// <see cref="SessionDisposeTimeout"/>; in Tests kürzer injizierbar).</summary>
    private readonly TimeSpan _sessionDisposeTimeout;

    /// <summary>Endliches internes Timeout des MCP-Tokenwiderrufs (Datenbankarbeit).</summary>
    private static readonly TimeSpan TokenRevocationTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Harte Zeitkappe beim Warten auf das Retry-Gate. Alle kritischen Abschnitte sind
    /// selbst zeitlich gekappt; diese zusätzliche Grenze verhindert fail-closed jedes denkbare
    /// irreversible Verklemmen beim Zusammenführen des Nachweisstands.</summary>
    private static readonly TimeSpan TeardownRetryGateWaitTimeout = TimeSpan.FromSeconds(30);

    private static void RefreshProcessProof(PendingTeardownReference reference)
    {
        if (reference.ProcessTreeEnded)
            return;
        if (reference.Session is null)
        {
            reference.ProcessTreeEnded = true;
            reference.ProcessError = null;
            return;
        }
        if (reference.Session is not IOrchestrationAgentSessionTerminationEvidence evidence)
        {
            reference.ProcessError = "Das Backend liefert keine Beendigungsnachweise für den Agentenprozessbaum.";
            return;
        }
        if (!evidence.IsAgentProcessTreeTerminated)
        {
            reference.ProcessError = evidence.AgentProcessTerminationError ?? reference.ProcessError ?? "Das Prozessbaumende wurde weiterhin nicht nachgewiesen.";
            return;
        }
        if (evidence.IsAgentProcessTerminationProofDegraded)
        {
            // Der degradierte PID-/Startzeit-Fallback kann positive Enden der beobachteten
            // Prozesse erkennen, aber niemals ausschließen, dass ein toter Zwischenprozess nach
            // dem letzten Snapshot noch einen Nachkommen erzeugt hat. Für irreversible
            // Lebenszyklusübergänge ist das fail-closed kein verlässlicher Prozessendenachweis.
            // Betriebskonsequenz, die der Text ehrlich benennen muss: Die Degradation wird beim
            // Dispose einmalig aus „kein Job Object" bestimmt und innerhalb derselben
            // Anwendungsinstanz niemals revidiert — der wiederholte Nachweis ist auf einem
            // System ohne nutzbare Job Objects grundsätzlich aussichtslos. Der reale Ausweg ist
            // ein Anwendungsneustart, weil diese harte Quarantäne flüchtig ist; auch der
            // kontrollierte Abschluss löscht Bindung oder Sessiondaten erst nach reliablem
            // Nachweis und darf diese Sicherheitsgrenze nicht umgehen. Das Reaper-Polling bleibt
            // dennoch begrenzt und unschädlich: exponentieller Backoff, gedeckelt auf einen
            // Versuch je Minute und Projekt, jeweils nur wenige Prozess-Existenzprüfungen.
            reference.ProcessError = "Der Prozessendenachweis ist degradiert (kein OS-Job-Object); spät erzeugte Nachkommen sind nicht zuverlässig ausgeschlossen. Ein degradiert erzeugter Nachweis kann grundsätzlich nicht als verlässlich gelten — die wiederholte Prüfung bleibt in diesem Fall ohne Aussicht auf Erfolg; erst ein Neustart der Anwendung gibt den Übergang frei.";
            return;
        }
        reference.ProcessTreeEnded = true;
        reference.ProcessError = null;
    }

    /// <summary>Gesamtbudget der seriellen Referenzbearbeitung unter dem Teardown-Retry-Gate.
    /// Die Widerrufs-I/O läuft seriell im Gate, je Referenz bis zu
    /// <see cref="TokenRevocationTimeout"/> — ohne Obergrenze der Summe wüchse die Gate-Haltedauer
    /// linear mit der Zahl unbewiesener Referenzen und ließe nebenläufige Teardowns artefaktisch
    /// in die 30-Sekunden-Wartekappe des Merge-Pfads laufen (falsche unreliable Evidence, obwohl
    /// sachlich alles in Ordnung sein kann). Das Budget liegt bewusst unter dieser Kappe;
    /// unbearbeitete Referenzen bleiben durable im Speicher und werden im nächsten Retry-Zyklus
    /// fortgesetzt — die Richtung bleibt fail-closed, der Reaper heilt den Zustand selbst.
    /// Bemessung: Das Budget liegt mit 15 s um mehr als das einzelne Widerrufs-Timeout (10 s)
    /// unter der 30-s-Mergekappe des Gates — selbst ein genau an der Budgetgrenze begonnener
    /// hängender Widerruf hält das Gate damit nie länger als die Kappe.</summary>
    private static readonly TimeSpan TeardownGateWorkBudget = TimeSpan.FromSeconds(15);

    /// <summary>Bearbeitet die offenen Teardown-Referenzen seriell unter dem Retry-Gate:
    /// Nachweisaktualisierung je Referenz und idempotenter Tokenwiderruf, solange das Gesamtbudget
    /// reicht. Referenzen ohne Sessionkennung gelten ohnehin als widerrufen. Wird das Budget
    /// erreicht, bleiben die restlichen Widerrufe unangetastet offen und werden im nächsten
    /// Retry-Zyklus fortgesetzt, statt das Gate unbegrenzt zu halten.</summary>
    private async Task ProcessTeardownReferencesUnderGateAsync(PendingTeardownReference[] references, CancellationToken revocationCt, string revocationFailureLogMessage)
    {
        var budget = System.Diagnostics.Stopwatch.StartNew();
        var budgetExhausted = false;
        foreach (var reference in references)
        {
            RefreshProcessProof(reference);
            if (reference.TokenRevoked)
                continue;
            if (reference.SessionKey is null)
            {
                reference.TokenRevoked = true;
                reference.TokenError = null;
                continue;
            }
            if (budget.Elapsed >= TeardownGateWorkBudget)
            {
                if (!budgetExhausted)
                {
                    budgetExhausted = true;
                    _logger.LogWarning("Das Gesamtbudget der Teardown-Referenzbearbeitung für Projekt {ProjektId} ist erreicht; die verbleibenden Tokenwiderrufe werden dem nächsten Retry-Zyklus überlassen, statt das Nachweis-Gate unbegrenzt zu halten.", _projectId);
                }
                continue;
            }

            var revocation = await RevokeTokenWithTimeoutAsync(reference.SessionKey, revocationCt).ConfigureAwait(false);
            reference.TokenRevoked = revocation.Revoked;
            reference.TokenError = revocation.Error;
            if (!revocation.Revoked)
            {
                _logger.LogDebug(revocationFailureLogMessage, _projectId, revocation.Error ?? "unbekannt");
            }
        }
    }

    private async Task<(bool Revoked, string? Error)> RevokeTokenWithTimeoutAsync(string sessionKey, CancellationToken ct)
    {
        using var revocationTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        revocationTimeout.CancelAfter(_tokenRevocationTimeout);
        var revocationTask = _mcpServer.EndSessionAsync(_projectId, sessionKey, revocationTimeout.Token);
        var completed = await Task.WhenAny(revocationTask, Task.Delay(_tokenRevocationTimeout, CancellationToken.None)).ConfigureAwait(false);
        if (completed != revocationTask)
        {
            // Ein nicht kooperativ hängender Widerruf darf weder den Erst-Teardown noch den
            // Reaper-Retry über das interne Zeitlimit hinaus festhalten. Der Hintergrundaufruf
            // wird abgebrochen und fehlerbeobachtet; der Nachweis bleibt fail-closed offen.
            try { revocationTimeout.Cancel(); }
            catch (ObjectDisposedException) { }
            _ = revocationTask.ContinueWith(
                static (faulted, _) => { _ = faulted.Exception; },
                null,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return (false, "Der Widerruf überschritt das interne Zeitlimit.");
        }

        try
        {
            await revocationTask.ConfigureAwait(false);
            return (true, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, ex is OperationCanceledException
                ? "Der Widerruf überschritt das interne Zeitlimit."
                : OrchestrationSecretRedactor.Redact(ex.Message));
        }
    }

    private OrchestrationSessionTeardownEvidence PruneAndAggregatePendingTeardownEvidence()
    {
        if (Volatile.Read(ref _abandonedEstablishmentCleanupsInFlight) > 0)
        {
            // Ein gekappter Etablierungsstart ist noch nicht abgeschlossen nachgeräumt: Ob aus
            // ihm noch ein Agentenprozess materialisiert, ist ungeklärt — der Nachweis darf
            // nicht vakuum-artig als erbracht gelten.
            return new OrchestrationSessionTeardownEvidence(
                false,
                false,
                "Ein zeitlich gekappter, verwaister Sessionstart ist noch nicht abgeschlossen nachgeräumt; der Prozess- und Token-Nachweis ist erst nach seinem Ende möglich.");
        }

        PendingTeardownReference[] unresolved;
        lock (_pendingTeardownReferencesSync)
        {
            _pendingTeardownReferences.RemoveAll(x => x.IsReliable);
            unresolved = _pendingTeardownReferences.ToArray();
        }
        if (unresolved.Length == 0)
            return new OrchestrationSessionTeardownEvidence(true, true, null);

        var processTreeEnded = unresolved.All(x => x.ProcessTreeEnded);
        var tokenRevoked = unresolved.All(x => x.TokenRevoked);
        var failureParts = new List<string>(2);
        if (!processTreeEnded)
        {
            var detail = unresolved.Where(x => !x.ProcessTreeEnded).Select(x => x.ProcessError).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            failureParts.Add("Prozessbaumende nicht nachgewiesen für " + unresolved.Count(x => !x.ProcessTreeEnded).ToString(System.Globalization.CultureInfo.InvariantCulture) + " Teardown-Referenz(en)" + (detail is null ? string.Empty : ": " + detail));
        }
        if (!tokenRevoked)
        {
            var detail = unresolved.Where(x => !x.TokenRevoked).Select(x => x.TokenError).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            failureParts.Add("MCP-Sessionzugang nicht widerrufen für " + unresolved.Count(x => !x.TokenRevoked).ToString(System.Globalization.CultureInfo.InvariantCulture) + " Teardown-Referenz(en)" + (detail is null ? string.Empty : ": " + detail));
        }
        return new OrchestrationSessionTeardownEvidence(
            processTreeEnded,
            tokenRevoked,
            failureParts.Count == 0 ? "Teardown-Nachweis unvollständig." : string.Join(" | ", failureParts));
    }

    private async Task<OrchestrationSessionTeardownEvidence> TeardownSessionAsync()
    {
        // Teardowns sind hostweit serialisiert. Das ist sicherheitskritisch: Der erste Teardown
        // entfernt die aktiven Referenzen bewusst sofort aus dem laufenden Zustand und legt sie
        // als nicht-geheime Teardown-Referenzen beiseite. Ein reentranter zweiter Teardown (z. B.
        // erzwungene Host-Entsorgung während der kontrollierten Pluginwechsel-Beendigung) darf
        // diesen Zwischenstand nicht als „es gab nie eine Session/einen Token" missdeuten und
        // dadurch eine falsche vollständige Evidence schreiben. Er wartet deshalb auf denselben
        // serialisierten Teardown statt eine eigene leere Beobachtung zu veröffentlichen.
        await _teardownOperationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await TeardownSessionCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _teardownOperationGate.Release();
        }
    }

    private async Task<OrchestrationSessionTeardownEvidence> TeardownSessionCoreAsync()
    {
        var session = _session;
        var sessionKey = _sessionKey;
        _session = null;
        _sessionKey = null;
        _sessionOrchestrationRulebook = null;
        _sessionIsUserPromptOnly = false;
        _hasActiveAgentSession = false;

        // Jeder verworfene aktive Agent ist eine eigenständige offene Teardown-Referenz.
        // Frühere unbewiesene Referenzen bleiben ausdrücklich erhalten: Sie dürfen weder durch
        // diese jüngere Referenz überschrieben noch allein deshalb als beendet gewertet werden,
        // weil ihre aktive Feldreferenz bereits leer ist.
        PendingTeardownReference? currentReference = null;
        if (session is not null || sessionKey is not null)
        {
            currentReference = new PendingTeardownReference(session, sessionKey);
            lock (_pendingTeardownReferencesSync)
            {
                _pendingTeardownReferences.Add(currentReference);
            }
        }

        if (session is not null)
        {
            try
            {
                var disposeTask = session.DisposeAsync().AsTask();
                var completed = await Task.WhenAny(disposeTask, Task.Delay(_sessionDisposeTimeout)).ConfigureAwait(false);
                if (completed == disposeTask)
                {
                    await disposeTask.ConfigureAwait(false);
                }
                else
                {
                    // Die überzogene Entsorgung läuft im Hintergrund weiter und wird zuverlässig
                    // beobachtet (kein unobserved exception); die Referenz bleibt für den
                    // dynamischen Nachweis erhalten.
                    _ = disposeTask.ContinueWith(
                        static (faulted, _) => { _ = faulted.Exception; },
                        null,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    if (currentReference is not null)
                        currentReference.ProcessError = "Die Entsorgung des Agentenprozesses überschritt das interne Zeitlimit.";
                    _logger.LogWarning("Die Entsorgung der Orchestrierungs-Session für Projekt {ProjektId} überschritt das interne Zeitlimit von {Sekunden} s; das Prozessbaumende gilt zunächst als nicht nachgewiesen.", _projectId, _sessionDisposeTimeout.TotalSeconds);
                }
            }
            catch (Exception ex)
            {
                if (currentReference is not null)
                    currentReference.ProcessError = OrchestrationSecretRedactor.Redact(ex.Message);
                _logger.LogDebug("Fehler beim Entsorgen der Orchestrierungs-Session für Projekt {ProjektId}. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
            }
        }

        // Nachweisaktualisierung, Tokenwiderrufe und das Entfernen vollständig nachgewiesener
        // Referenzen laufen unter dem Retry-Gate. Dadurch können Erst-Teardown und Reaper weder
        // Teilmachweise zurücknehmen noch sich beim letzten Veröffentlichungsschritt verlieren.
        using var gateWaitTimeout = new CancellationTokenSource(TeardownRetryGateWaitTimeout);
        try
        {
            await _teardownRetryGate.WaitAsync(gateWaitTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (gateWaitTimeout.IsCancellationRequested)
        {
            // Der Gate-Inhaber ist zwar intern gekappt, kann aber bei mehreren offenen Referenzen
            // endlich länger brauchen als diese Wartezeit. Der Teardown bleibt fail-closed offen;
            // die Referenzen sind bereits durable im Speicher des Hosts und der Reaper kann den
            // Nachweis später erneut zusammenführen, statt irreversibel zu verklemmen.
            const string gateError = "Die Zusammenführung des Teardown-Nachweises überschritt das interne Zeitlimit.";
            _logger.LogWarning("{Fehler} Projekt: {ProjektId}", gateError, _projectId);
            return new OrchestrationSessionTeardownEvidence(false, false, gateError);
        }

        try
        {
            PendingTeardownReference[] references;
            lock (_pendingTeardownReferencesSync)
            {
                references = _pendingTeardownReferences.Where(x => !x.IsReliable).ToArray();
            }

            await ProcessTeardownReferencesUnderGateAsync(references, CancellationToken.None, "Der MCP-Sessionzugang für Projekt {ProjektId} konnte nicht widerrufen werden. Fehler: {Fehler}").ConfigureAwait(false);

            var evidence = PruneAndAggregatePendingTeardownEvidence();
            if (_pluginSwitchTerminationRequested)
                _pluginSwitchTeardownEvidence = evidence;
            return evidence;
        }
        finally
        {
            _teardownRetryGate.Release();
        }
    }


    private static string DescribeExceptionSecretFree(Exception ex)
        => ex.GetType().Name + ": " + OrchestrationSecretRedactor.Redact(ex.Message);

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
            _logger.LogWarning("Der Session-Lebenszyklus-Auditeintrag für Projekt {ProjektId} konnte nicht geschrieben werden. Fehler: {Fehler}", _projectId, DescribeExceptionSecretFree(ex));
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
