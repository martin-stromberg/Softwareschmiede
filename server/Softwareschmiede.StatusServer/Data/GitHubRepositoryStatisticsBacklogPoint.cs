namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistierte tägliche Backlog-Stützstelle eines Repositories.</summary>
public sealed class GitHubRepositoryStatisticsBacklogPoint
{
    /// <summary>Die numerische GitHub-Repository-Id (Teil des zusammengesetzten Primärschlüssels).</summary>
    public long RepositoryId { get; set; }

    /// <summary>Datumsschlüssel im Format <c>yyyy-MM-dd</c> (Teil des zusammengesetzten Primärschlüssels).</summary>
    public string DateKey { get; set; } = string.Empty;

    /// <summary>Offener Backlog am Ende des lokalen Kalendertags.</summary>
    public int BacklogEnd { get; set; }
}
