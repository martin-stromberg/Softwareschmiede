namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Kontrolliertes Abbruchsignal einer Lease-Aktivierung: Die owner-geprüfte
/// Lease-Erneuerung hat festgestellt, dass der persistierte Sync-Zustand nicht mehr dieser
/// Aktivierung gehört (Übernahme durch einen anderen Worker nach verwaist geglaubter Lease
/// oder bereits erfolgter Abschluss). Die Aktivierung endet still, ohne fremde Fortschritts-,
/// Fehler- oder Abschlusszustände zu überschreiben; der neue Lease-Besitzer führt den Lauf
/// weiter. Diese Ausnahme ist kein fachlicher Fehler und erzeugt daher weder einen
/// Fehlerstatus noch einen Wiederanlauf.</summary>
internal sealed class RepositoryStatisticsLeaseLostException : Exception
{
    /// <summary>Erstellt die Ausnahme.</summary>
    /// <param name="repositoryId">Die numerische GitHub-Repository-Id des betroffenen Laufs.</param>
    public RepositoryStatisticsLeaseLostException(long repositoryId)
        : base("Die Lease des Statistik-Laufs für Repository " + repositoryId + " gehört nicht mehr dieser Aktivierung.")
    {
        RepositoryId = repositoryId;
    }

    /// <summary>Die numerische GitHub-Repository-Id des betroffenen Laufs.</summary>
    public long RepositoryId { get; }
}
