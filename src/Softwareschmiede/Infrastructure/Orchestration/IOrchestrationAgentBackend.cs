namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Starteingabe für einen isolierten Orchestrierungs-Agentenprozess.</summary>
/// <param name="ProjectId">Das orchestrierte Projekt.</param>
/// <param name="SystemPromptMarkdown">Der vollständige anwendungsverwaltete Systemprompt,
/// der primär über das Agent-Profil etabliert wird.</param>
/// <param name="SessionKey">Die vom Host vergebene korrelierende Session-Kennung dieses
/// Prozessstarts, an die der interne MCP-Zugang gebunden wird. Sie ist bewusst nicht die
/// ACP-SessionId (die erst nach <c>session/new</c> bekannt ist), sondern der technische
/// Bindungs- und Widerrufskontext des Tokens.</param>
/// <param name="SessionRootPath">Geschütztes Wurzelverzeichnis der Session. Bei einem Neustart
/// mit <c>session/load</c> wird dasselbe Verzeichnis wiederverwendet, damit das kontrollierte
/// <c>COPILOT_HOME</c> und die Session-Historie erhalten bleiben.</param>
/// <param name="UserPromptOnly">Ob diese Session im eingeschränkten Zwischenprompt-Modus ohne
/// Regelwerkverankerung gestartet wird. Der Modus ist ein unveränderlicher Session-Snapshot und
/// wird in die MCP-Sessionregistrierung übernommen: Ereignisdaten sind ausschließlich
/// regelwerkverankerten Sessions zugänglich.</param>
public sealed record OrchestrationAgentProcessLaunch(
    Guid ProjectId,
    string SystemPromptMarkdown,
    string SessionKey,
    string SessionRootPath,
    bool UserPromptOnly = false);

/// <summary>Eine laufende, isolierte Orchestrierungs-Agenten-Session. Prompt- und
/// Lebenszyklusmethoden werden vom aufrufenden Host sequenziell genutzt; die reine Entnahme
/// beobachteter Updates über <see cref="IOrchestrationAgentSession.DrainUpdates"/> ist dagegen
/// ausdrücklich thread-sicher zu implementieren, damit der Host während eines laufenden Turns
/// zeitnah durable Verlaufsteile persistieren kann.</summary>
public interface IOrchestrationAgentSession : IAsyncDisposable
{
    /// <summary>Die aktuelle ACP-SessionId; <see langword="null"/> vor dem ersten session/new.</summary>
    string? SessionId { get; }

    /// <summary>Erzeugt eine neue ACP-Session (session/new) und liefert ihre SessionId.</summary>
    Task<string> StartNewSessionAsync(CancellationToken ct);

    /// <summary>Lädt eine frühere ACP-Session (session/load). Erneut eintreffende historische
    /// Updates werden von der zertifizierten ACP-Hülle idempotent verarbeitet. Wirft eine
    /// <see cref="OrchestrationSessionLoadException"/>, wenn die Session nicht ladbar ist
    /// (fachlich veraltet, beschädigt oder dem Agenten unbekannt).</summary>
    Task LoadSessionAsync(string sessionId, CancellationToken ct);

    /// <summary>Sendet einen Prompt und kehrt erst mit dem quittierten Prompt-Frame am Ende
    /// des Agenten-Turns zurück. Ein Kommunikations- oder Prozessfehler wird als Ausnahme
    /// signalisiert — die Zustellung gilt dann als nicht quittiert.</summary>
    Task SendPromptAndWaitTurnEndAsync(string prompt, CancellationToken ct);

    /// <summary>Bricht den aktuell aktiven Turn protokollkorrekt ab (best effort). Die Methode
    /// ersetzt niemals den anschließenden Session-Teardown: Sie gibt dem Agenten nur die
    /// protokollgemäße Gelegenheit, den Remote-Turn zu beenden, bevor Prozessende und
    /// Tokenwiderruf den endgültigen sicheren Zustand herstellen. Ohne aktiven Turn oder
    /// Session-ID ist sie ein No-op.</summary>
    Task CancelActiveTurnAsync(CancellationToken ct);

    /// <summary>Entnimmt alle seit der letzten Entnahme beobachteten ACP-Session-Updates.
    /// Implementierungen müssen diese Entnahme gegenüber dem gleichzeitigen Eintreffen neuer
    /// Updates thread-sicher machen. Die Methode ist bewusst destruktiv lesend: Der Orchestrierungshost persistiert die
    /// kuratierten Updates durable und verhindert so sowohl Verlust als auch doppelte
    /// Verlaufsübernahme. Updates aus einem <c>session/load</c>-Replay tragen ihre Markierung.</summary>
    IReadOnlyList<OrchestratedAcpUpdateObservation> DrainUpdates();
}

/// <summary>Nachweisdiagnose des kontrollierten Endes eines Agenten. Produktive
/// Prozess-Backends müssen sie implementieren; auch prozesslose Test-/Aufzeichnungs-Backends
/// implementieren sie explizit mit steuerbarem simuliertem Erfolg/Fehler. Fehlt die Schnittstelle
/// dennoch, gilt die Beendigung fail-closed als unbewiesen.</summary>
public interface IOrchestrationAgentSessionTerminationEvidence
{
    /// <summary>Ob der Wurzelprozess und alle beim Beenden beobachteten Kindprozesse nachweisbar nicht mehr existieren.</summary>
    bool IsAgentProcessTreeTerminated { get; }

    /// <summary>Ob der positive Prozessendenachweis auf einem degradierten PID-/Startzeit-Fallback
    /// beruht, der nach dem letzten beobachteten Snapshot erzeugte Nachkommen nicht mehr sicher
    /// erfassen kann. Ein solcher Nachweis ist für irreversible Lebenszyklusübergänge unzuverlässig.</summary>
    bool IsAgentProcessTerminationProofDegraded { get; }

    /// <summary>Geheimnisfreier technischer Beendigungsfehler, falls vorhanden.</summary>
    string? AgentProcessTerminationError { get; }
}

/// <summary>Plugin-/testseitig austauschbare Fabrik isolierter Orchestrierungs-Agentenprozesse.</summary>
public interface IOrchestrationAgentBackend
{
    /// <summary>Stabile Plugin-ID des Backends.</summary>
    string PluginId { get; }

    /// <summary>Startet einen neuen isolierten Agentenprozess samt interner MCP-Anbindung.
    /// Der Aufruf erzeugt den sessionbezogenen MCP-Zugang (Token) selbständig.</summary>
    Task<IOrchestrationAgentSession> StartAsync(OrchestrationAgentProcessLaunch launch, CancellationToken ct);
}

/// <summary>Die angeforderte frühere Session ist nicht ladbar (fachlich veraltet, beschädigt,
/// dem Agenten unbekannt oder durch CLI-Update/COPILOT_HOME-Wechsel unbrauchbar). Der Host
/// behandelt dies einheitlich als kontrollierten Neuaufbau.</summary>
public sealed class OrchestrationSessionLoadException : Exception
{
    /// <summary>Erstellt die Ausnahme.</summary>
    public OrchestrationSessionLoadException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
