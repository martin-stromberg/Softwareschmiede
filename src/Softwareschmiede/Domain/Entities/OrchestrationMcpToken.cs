namespace Softwareschmiede.Domain.Entities;

/// <summary>Serverseitiger Hash eines session- und projektgebundenen Bearer-Tokens des internen
/// Orchestrierungs-MCP-Servers. Das eigentliche Token wird niemals persistiert.</summary>
public sealed class OrchestrationMcpToken
{
    /// <summary>Eindeutige ID des Tokendatensatzes.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Projekt, an das das Token fest gebunden ist.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Interne Orchestrierungs-Session, an die das Token fest gebunden ist.</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>SHA-256-Hash (hex, kleingeschrieben) des Bearer-Tokens.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>Erzeugungszeitpunkt des Tokens.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Widerrufszeitpunkt; <see langword="null"/> solange das Token aktiv ist.</summary>
    public DateTimeOffset? RevokedUtc { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
