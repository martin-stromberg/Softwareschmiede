namespace Softwareschmiede.StatusServer.Data;

/// <summary>Kumulativ-historischer Katalogeintrag eines eindeutig erkannten GitHub-Repositories.
/// Die numerische GitHub-Repository-Id ist die alleinige Identität; Owner/Name sind
/// veränderliche Anzeige- und API-Metadaten. Einmal bekannte Einträge werden nicht
/// automatisch entfernt („einmal bekannt, immer bekannt“).</summary>
public sealed class GitHubRepositoryCatalogEntry
{
    /// <summary>Die numerische GitHub-Repository-Id (Primärschlüssel).</summary>
    public long RepositoryId { get; set; }

    /// <summary>Aktuell bekannter Besitzer (Owner/Organisation) des Repositories.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Aktuell bekannter Repository-Name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Aktuell bekannter vollständiger Name im Format <c>owner/repo</c>.</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>Kleingeschriebene Normalform des vollständigen Namens für Vergleiche.</summary>
    public string FullNameNormalized { get; set; } = string.Empty;

    /// <summary>HTML-URL des Repositories bei GitHub, sofern bekannt.</summary>
    public string? HtmlUrl { get; set; }

    /// <summary>Erstellungszeitpunkt des Repositories bei GitHub, sofern bekannt.</summary>
    public DateTimeOffset? RepositoryCreatedUtc { get; set; }

    /// <summary>OR-verknüpfte historische Erkennungsquellen
    /// (<see cref="RepositoryDiscoverySource"/>-Flags als Ganzzahl).</summary>
    public int Sources { get; set; }

    /// <summary>Zeitpunkt der ersten serverseitigen Erkennung.</summary>
    public DateTimeOffset FirstSeenUtc { get; set; }

    /// <summary>Zeitpunkt der letzten Sichtung über irgendeine Erkennungsquelle.</summary>
    public DateTimeOffset LastSeenUtc { get; set; }

    /// <summary>Letzte Aktualisierung der kanonischen Metadaten.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }
}
