namespace Softwareschmiede.StatusServer.Options;

/// <summary>Gesamtkonfiguration des Status-Servers (Sektionen <c>App</c>, <c>GitHub</c>, <c>Page</c>).</summary>
public sealed class StatusServerOptions
{
    /// <summary>Optionaler URL-Unterpfad-Praefix fuer den Reverse-Proxy-Betrieb
    /// (z.B. <c>/softwareschmiede</c>), top-level Konfigurationsschluessel <c>PathBase</c>.
    /// Default leer = Betrieb auf dem Domain-Root (unveraendertes Verhalten).</summary>
    public string? PathBase { get; set; }

    /// <summary>Veraltungsschwellen der App-Sektionen (Sektion <c>App</c>).</summary>
    public AppSectionOptions App { get; set; } = new();

    /// <summary>Serverseitige GitHub-Aggregation (Sektion <c>GitHub</c>).</summary>
    public GitHubOptions GitHub { get; set; } = new();

    /// <summary>Aktualisierung der Status-Seite (Sektion <c>Page</c>).</summary>
    public PageOptions Page { get; set; } = new();
}

/// <summary>Veraltungsschwelle der App-Sektionen (Sektion <c>App</c>).</summary>
public sealed class AppSectionOptions
{
    /// <summary>Zeit in Sekunden, nach der ein fehlender Snapshot bei bestehender Verbindung
    /// als veraltet markiert wird (Standard: 300).</summary>
    public int StaleAfterSeconds { get; set; } = 300;
}

/// <summary>Serverseitige GitHub-Aggregation (Sektion <c>GitHub</c>).</summary>
public sealed class GitHubOptions
{
    /// <summary>Zu aggregierende Repositories im Format <c>owner/repo</c>.</summary>
    public List<string> Repositories { get; set; } = [];

    /// <summary>Optionales Read-Token für die GitHub-API (erhöht das Rate-Limit).</summary>
    public string? Token { get; set; }

    /// <summary>Mindestabstand zwischen zwei Abrufen desselben Endpunkts in Sekunden (Standard: 60).</summary>
    public int CacheTtlSeconds { get; set; } = 60;

    /// <summary>Opt-in-Schalter für die automatische Repository-Erkennung (Standard: <see langword="false"/>).</summary>
    public bool AutoDiscover { get; set; }

    /// <summary>Kommagetrennte GitHub-Affiliation für <c>/user/repos</c> (Standard: <c>owner</c>).</summary>
    public string AutoDiscoverAffiliation { get; set; } = "owner";

    /// <summary>Sichtbarkeitsfilter der Discovery: <c>public</c>, <c>all</c> oder <c>private</c> (Standard: <c>public</c>).</summary>
    public string AutoDiscoverVisibility { get; set; } = "public";

    /// <summary>Sortierfeld der Discovery: <c>created</c>, <c>updated</c>, <c>pushed</c> oder <c>full_name</c> (Standard: <c>full_name</c>).</summary>
    public string AutoDiscoverSort { get; set; } = "full_name";

    /// <summary>Optionale Sortierrichtung <c>asc</c>/<c>desc</c>; <see langword="null"/> nutzt <c>asc</c> bei <c>full_name</c>, sonst <c>desc</c>.</summary>
    public string? AutoDiscoverSortDirection { get; set; }

    /// <summary>Maximale Anzahl zusätzlich auto-erkanter Repositories; <c>0</c> bedeutet unbegrenzt (Standard: 0).</summary>
    public int AutoDiscoverMaxRepositories { get; set; }

    /// <summary>Archivierte Repositories in die Discovery einbeziehen (Standard: <see langword="false"/>).</summary>
    public bool AutoDiscoverIncludeArchived { get; set; }

    /// <summary>Forks in die Discovery einbeziehen (Standard: <see langword="false"/>).</summary>
    public bool AutoDiscoverIncludeForks { get; set; }

    /// <summary>Owner für die tokenlose öffentliche Repository-Erkennung über <c>/users/{owner}/repos</c> (Standard: <see langword="null"/>).</summary>
    public string? AutoDiscoverPublicOwner { get; set; }

    /// <summary>Interner Test-/Diagnose-Override der API-Basisadresse ausschließlich für den
    /// read-only named Client <c>github-status</c> (hermetische Test-/Abnahmeinfrastruktur;
    /// keine zugesicherte GitHub-Enterprise-Unterstützung). Update-, App-Auth-, Installations-
    /// und Reconciliation-Clients bleiben unverändert auf <c>api.github.com</c> fixiert.</summary>
    public string ApiBaseUrl { get; set; } = "https://api.github.com/";
}

/// <summary>Aktualisierung der Status-Seite (Sektion <c>Page</c>).</summary>
public sealed class PageOptions
{
    /// <summary>Meta-Refresh-Intervall der Status-Seite in Sekunden (Standard: 15).</summary>
    public int RefreshSeconds { get; set; } = 15;
}
