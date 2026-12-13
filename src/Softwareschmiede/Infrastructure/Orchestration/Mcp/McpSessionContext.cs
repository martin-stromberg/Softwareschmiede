namespace Softwareschmiede.Infrastructure.Orchestration.Mcp;

/// <summary>Authentifizierter, token-gebundener Ausführungskontext eines MCP-Aufrufs.</summary>
/// <param name="ProjectId">Projekt, an das das Token gebunden ist.</param>
/// <param name="SessionId">Orchestrierungs-Session, an die das Token gebunden ist.</param>
/// <param name="CurrentBatchId">Serverseitig aktuell offener Zustell-Batch der Session.</param>
public sealed record McpSessionContext(Guid ProjectId, string SessionId, Guid? CurrentBatchId);
