namespace Softwareschmiede.Infrastructure.Orchestration.Mcp;

/// <summary>Authentifizierter, token-gebundener Ausführungskontext eines MCP-Aufrufs.</summary>
/// <param name="ProjectId">Projekt, an das das Token gebunden ist.</param>
/// <param name="SessionId">Orchestrierungs-Session, an die das Token gebunden ist.</param>
/// <param name="CurrentBatchId">Serverseitig aktuell offener Zustell-Batch der Session.</param>
/// <param name="IsUserPromptOnly">Ob die Session im eingeschränkten Zwischenprompt-Modus ohne
/// Regelwerkverankerung registriert wurde. Der Modus ist ein unveränderlicher Snapshot des
/// Sessionstarts: Ereignisdaten werden ausschließlich regelwerkverankerten Sessions exponiert,
/// auch wenn der globale Projektzustand zwischenzeitlich regelwerkgesteuert ist.</param>
public sealed record McpSessionContext(Guid ProjectId, string SessionId, Guid? CurrentBatchId, bool IsUserPromptOnly = false);
