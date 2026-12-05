namespace Softwareschmiede.StatusServer.Data;

/// <summary>Persistent erkannte Installation einer verwalteten GitHub App. Die
/// Installation ist eindeutig über die Kombination aus serverseitiger Anbindungs-Id
/// und numerischer GitHub-Installations-Id bestimmt — mehrere Installationen derselben
/// App (auch überlappend) bleiben so getrennt führbar.</summary>
public sealed class GitHubAppInstallation
{
    /// <summary>Die serverseitige Zeilen-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Die serverseitige Anbindungs-Id der zugehörigen GitHub App.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Die numerische GitHub-Installations-Id.</summary>
    public long InstallationId { get; set; }

    /// <summary>Der Login des Kontos, auf dem die App installiert ist (Benutzer oder Organisation).</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Der Kontotyp (<c>User</c> oder <c>Organization</c>), sofern von GitHub gemeldet.</summary>
    public string AccountType { get; set; } = string.Empty;

    /// <summary>Der Zeitpunkt, zu dem diese Installation erstmals serverseitig erkannt wurde.</summary>
    public DateTimeOffset CreatedUtc { get; set; }

    /// <summary>Der Zeitpunkt der letzten Aktualisierung bzw. Bestätigung dieser Installation.</summary>
    public DateTimeOffset UpdatedUtc { get; set; }

    /// <summary>Die dieser Installation zugeordneten Repositories.</summary>
    public List<GitHubAppInstallationRepository> Repositories { get; set; } = new();
}

/// <summary>Zuordnung eines GitHub-Repositories zu einer App-Installation. Dieselbe
/// GitHub-Repository-Id darf in mehreren Installationen (derselben oder verschiedener
/// Apps) vorkommen — jede Zuordnung ist ein eigener, getrennter Datensatz.</summary>
public sealed class GitHubAppInstallationRepository
{
    /// <summary>Die serverseitige Zeilen-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Die serverseitige Zeilen-Id der zugehörigen Installation.</summary>
    public Guid InstallationRowId { get; set; }

    /// <summary>Die numerische GitHub-Repository-Id.</summary>
    public long RepositoryId { get; set; }

    /// <summary>Der vollständige Repository-Name im Format <c>besitzer/name</c>.</summary>
    public string FullName { get; set; } = string.Empty;

    /// <summary>Der Zeitpunkt, zu dem diese Zuordnung erstmals serverseitig erkannt wurde.</summary>
    public DateTimeOffset CreatedUtc { get; set; }
}
