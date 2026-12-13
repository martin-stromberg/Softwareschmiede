using System.Net;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Typisierte, tokenfreie Fehler des GitHub-Statistikzugriffs.
/// Response-Bodies, Authorization-Header und Token werden niemals übernommen.</summary>
public sealed class GitHubRepositoryStatisticsApiException : Exception
{
    /// <summary>Erstellt die typisierte API-Ausnahme.</summary>
    /// <param name="category">Die Fehlerkategorie (<c>rate-limit</c>, <c>secondary-rate-limit</c>,
    /// <c>authentication</c>, <c>not-found</c>, <c>server</c>, <c>network</c>, <c>timeout</c>,
    /// <c>invalid-response</c>).</param>
    /// <param name="message">Der kategorisierte, tokenfreie deutsche Fehlertext.</param>
    /// <param name="statusCode">Der HTTP-Statuscode, sofern eine Antwort vorlag.</param>
    /// <param name="retryAtUtc">Der API-gelieferte früheste Wiederholungszeitpunkt, sofern bekannt.</param>
    /// <param name="innerException">Die optionale innere Ausnahme.</param>
    public GitHubRepositoryStatisticsApiException(
        string category,
        string message,
        HttpStatusCode? statusCode = null,
        DateTimeOffset? retryAtUtc = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Category = category;
        StatusCode = statusCode;
        RetryAtUtc = retryAtUtc;
    }

    /// <summary>Die Fehlerkategorie.</summary>
    public string Category { get; }

    /// <summary>Der HTTP-Statuscode, sofern eine Antwort vorlag.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>Der früheste Wiederholungszeitpunkt aus den Headersignalen, sofern bekannt.</summary>
    public DateTimeOffset? RetryAtUtc { get; }

    /// <summary>Kategorie für erschöpfte Primär-Rate-Limits.</summary>
    public const string CategoryRateLimit = "rate-limit";

    /// <summary>Kategorie für sekundäre Rate-Limits.</summary>
    public const string CategorySecondaryRateLimit = "secondary-rate-limit";

    /// <summary>Kategorie für Authentifizierungs-/Berechtigungsfehler.</summary>
    public const string CategoryAuthentication = "authentication";

    /// <summary>Kategorie für nicht gefundene Ressourcen.</summary>
    public const string CategoryNotFound = "not-found";

    /// <summary>Kategorie für serverseitige GitHub-Fehler (5xx).</summary>
    public const string CategoryServer = "server";

    /// <summary>Kategorie für Netzwerkfehler ohne Antwort.</summary>
    public const string CategoryNetwork = "network";

    /// <summary>Kategorie für Zeitüberschreitungen.</summary>
    public const string CategoryTimeout = "timeout";

    /// <summary>Kategorie für fachlich ungültige Antworten.</summary>
    public const string CategoryInvalidResponse = "invalid-response";
}
