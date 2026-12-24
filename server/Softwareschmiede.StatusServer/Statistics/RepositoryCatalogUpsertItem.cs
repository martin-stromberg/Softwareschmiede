using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Eine einzelne, bereits eindeutig numerisch identifizierte Katalogbeobachtung
/// für den gebündelten Upsert des Repository-Katalogs.</summary>
/// <param name="RepositoryId">Die numerische GitHub-Repository-Id.</param>
/// <param name="Owner">Der bekannte Besitzer.</param>
/// <param name="Name">Der bekannte Repository-Name.</param>
/// <param name="HtmlUrl">Die HTML-URL, sofern bekannt.</param>
/// <param name="RepositoryCreatedUtc">Der Erstellungszeitpunkt des Repositories, sofern bekannt.</param>
/// <param name="Source">Die Erkennungsquelle dieser Sichtung.</param>
/// <param name="UpdateCanonicalMetadata">Gibt an, ob kanonische Metadaten übernommen werden dürfen.</param>
public sealed record RepositoryCatalogUpsertItem(
    long RepositoryId,
    string Owner,
    string Name,
    string? HtmlUrl,
    DateTimeOffset? RepositoryCreatedUtc,
    RepositoryDiscoverySource Source,
    bool UpdateCanonicalMetadata);
