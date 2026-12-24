namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Kanonische, tokenfreie Repository-Metadaten einer GitHub-Antwort.</summary>
/// <param name="RepositoryId">Die numerische GitHub-Repository-Id.</param>
/// <param name="Owner">Der kanonische Besitzer.</param>
/// <param name="Name">Der kanonische Repository-Name.</param>
/// <param name="FullName">Der kanonische vollständige Name.</param>
/// <param name="HtmlUrl">Die HTML-URL, sofern vorhanden.</param>
/// <param name="CreatedUtc">Der Erstellungszeitpunkt des Repositories, sofern vorhanden.</param>
/// <param name="ResponseDateUtc">Der HTTP-<c>Date</c>-Header der Antwort (GitHub-Zeit), sofern gültig.</param>
public sealed record GitHubRepositoryMetadataResult(
    long RepositoryId,
    string Owner,
    string Name,
    string FullName,
    string? HtmlUrl,
    DateTimeOffset? CreatedUtc,
    DateTimeOffset? ResponseDateUtc);

/// <summary>Ein roher Listeneintrag des GitHub-Issues-Endpunkts vor dem PR-Filter.</summary>
/// <param name="IssueId">Die globale numerische GitHub-Issue-Id.</param>
/// <param name="Number">Die Nummer innerhalb des Repositories.</param>
/// <param name="State">Der normalisierte Zustand.</param>
/// <param name="CreatedUtc">Der Erstellungszeitpunkt.</param>
/// <param name="UpdatedUtc">Der Aktualisierungszeitpunkt.</param>
/// <param name="ClosedUtc">Der Schließzeitpunkt, sofern geschlossen.</param>
/// <param name="IsPullRequest">Gibt an, ob der Eintrag ein Pull Request ist.</param>
/// <param name="RepositoryUrl">Die namensbasierte <c>repository_url</c> des Payloads, sofern vorhanden.
/// Sie ist namens- und nicht id-basiert und daher allein kein numerischer Identitätsbeweis.</param>
public sealed record GitHubRepositoryIssueItem(
    long IssueId,
    long Number,
    string State,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? ClosedUtc,
    bool IsPullRequest,
    string? RepositoryUrl = null);

/// <summary>Ergebnis einer rohen Issues-Listenseite.</summary>
/// <param name="Items">Die validierten Rohdatensätze der Seite (inklusive Pull Requests).</param>
/// <param name="ResponseDateUtc">Der HTTP-<c>Date</c>-Header der Antwort, sofern gültig.</param>
public sealed record GitHubRepositoryIssuePageResult(
    IReadOnlyList<GitHubRepositoryIssueItem> Items,
    DateTimeOffset? ResponseDateUtc);
