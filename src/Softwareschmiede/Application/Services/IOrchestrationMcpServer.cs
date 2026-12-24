namespace Softwareschmiede.Application.Services;

/// <summary>Rückgabe eines kontrolliert erzeugten internen MCP-Session-Zugangs.</summary>
/// <param name="EndpointUrl">Loopback-Endpunkt des internen MCP-Servers.</param>
/// <param name="BearerToken">Einmalig im Klartext zurückgegebenes Bearer-Token; serverseitig wird nur dessen Hash abgelegt.</param>
/// <param name="ProjectId">Gebundenes Projekt.</param>
/// <param name="SessionId">Gebundene Orchestrierungs-Session.</param>
public sealed record OrchestrationMcpSessionAccess(string EndpointUrl, string BearerToken, Guid ProjectId, string SessionId);

/// <summary>Kontrollierte Laufzeitschnittstelle des internen Orchestrierungs-MCP-Servers.
/// Schritt 6 nutzt sie zum Erzeugen/Widerrufen sessionbezogener Tokens und zum serverseitigen
/// Führen des aktuellen Zustell-Batch-Kontexts.</summary>
public interface IOrchestrationMcpServer
{
    /// <summary>Loopback-MCP-Endpunkt des laufenden Servers; leer, solange der Host nicht gestartet ist.</summary>
    string EndpointUrl { get; }

    /// <summary>Erzeugt ein neues kryptografisch zufälliges Bearer-Token für genau ein Projekt und eine Session.
    /// <paramref name="userPromptOnly"/> bildet den unveränderlichen Modus-Snapshot der Session in der
    /// Registrierung ab: Eine ohne Regelwerkverankerung gestartete Zwischenprompt-Session darf auch dann keine
    /// Ereignisdaten lesen, wenn das Projekt zwischenzeitlich regelwerkgesteuert wird — die Autorisierung von
    /// <c>list_project_events</c> bindet damit an den Vertragskontext der abfragenden Session, nicht nur an den
    /// globalen Projektzustand.</summary>
    Task<OrchestrationMcpSessionAccess> StartSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default, bool userPromptOnly = false);

    /// <summary>Widerruft alle aktiven Tokens der angegebenen Session sofort.</summary>
    Task EndSessionAsync(Guid projectId, string sessionId, CancellationToken ct = default);

    /// <summary>Markiert einen Zustell-Batch serverseitig als aktuell offenen Aktionskontext der Session.</summary>
    void OpenDeliveryBatch(string sessionId, Guid batchId);

    /// <summary>Schließt den serverseitig geführten aktuellen Zustell-Batch der Session.</summary>
    void CloseDeliveryBatch(string sessionId, Guid batchId);

    /// <summary>Liefert den serverseitig aktuell offenen Zustell-Batch einer Session.</summary>
    Guid? GetCurrentDeliveryBatch(string sessionId);
}
