namespace Softwareschmiede.Domain.Entities;

/// <summary>Durabler, geheimnisfreier Verlaufseintrag der projektbezogenen
/// Orchestrierungs-Session. Die Tabelle ist ab ihrer Einführung die führende
/// Darstellungsquelle der UI; ACP-Replay-Updates werden nicht erneut als Wirkung oder
/// Verlauf übernommen.</summary>
public sealed class ProjectOrchestrationTranscriptEntry
{
    /// <summary>Eindeutige ID des Verlaufseintrags.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>ID des zugehörigen Projekts.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Zeitpunkt des Eintrags.</summary>
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Stabile Art des Eintrags (z. B. <c>lifecycle</c>, <c>event-batch</c>,
    /// <c>user</c>, <c>agent</c>, <c>thought</c>, <c>tool</c>, <c>plan</c>, <c>notice</c>,
    /// <c>error</c>).</summary>
    public string EntryType { get; set; } = string.Empty;

    /// <summary>Endanwender-lesbarer, geheimnisfreier Text des Eintrags.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Interne technische Session-Kennung des Hosts oder die ACP-SessionId, soweit bekannt.</summary>
    public string? SessionId { get; set; }

    /// <summary>Optionaler Zustell-Batch-Kontext.</summary>
    public Guid? BatchId { get; set; }

    /// <summary>Hostvergebene Kennung des logischen Orchestrierungs-Turns, dem dieser Eintrag
    /// zugeordnet ist; <see langword="null"/> für Legacy-Zeilen und turnunabhängige Hinweise.</summary>
    public string? TurnId { get; set; }

    /// <summary>Projektbezogene monotone Aufzeichnungsreihenfolge des konsolidierten
    /// Persistenzpfads; <see langword="null"/> für Legacy-Zeilen. Die Sequenz ordnet auch
    /// Einträge mit identischem Zeitstempel stabil, ohne zeitliche Nachbarschaft raten zu müssen.</summary>
    public long? Sequence { get; set; }

    /// <summary>Stabile Identität eines zusammenhängenden persistent fortgeschriebenen Beitrags
    /// (z. B. einer wachsenden Agentennachricht oder eines Werkzeugvorgangs); <see langword="null"/>
    /// für Legacy-Zeilen oder bewusst einzelne Hinweise.</summary>
    public string? GroupId { get; set; }

    /// <summary>Fachliche Korrelationskennung des Eintrags — bei Werkzeugen die ACP-ToolCall-ID,
    /// bei Ereignissen der EventKey; <see langword="null"/>, wenn keine belastbare Korrelation
    /// vorliegt. Es wird niemals aus zeitlicher Nähe eine Korrelation erfunden.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>Navigationseigenschaft zum Projekt.</summary>
    public Project Project { get; set; } = null!;
}
