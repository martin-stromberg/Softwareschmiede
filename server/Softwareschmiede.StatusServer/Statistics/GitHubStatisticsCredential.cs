using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Statistics;

/// <summary>Beschreibt einen Credential-Kandidaten für den GitHub-Statistikzugriff.
/// Tokenmaterial verbleibt ausschließlich im Prozessspeicher und wird niemals persistiert,
/// geloggt oder in HTML übernommen.</summary>
public sealed class GitHubStatisticsCredential
{
    private GitHubStatisticsCredential(
        GitHubRepositoryStatisticsCredentialKind kind,
        Guid? connectionId,
        long? installationId,
        string? patToken)
    {
        Kind = kind;
        ConnectionId = connectionId;
        InstallationId = installationId;
        PatToken = patToken;
    }

    /// <summary>Die Art der Credential-Identität.</summary>
    public GitHubRepositoryStatisticsCredentialKind Kind { get; }

    /// <summary>Die serverseitige Anbindungs-Id, sofern Installation.</summary>
    public Guid? ConnectionId { get; }

    /// <summary>Die numerische Installations-Id, sofern Installation.</summary>
    public long? InstallationId { get; }

    /// <summary>Das normalisierte PAT, ausschließlich prozessintern.</summary>
    internal string? PatToken { get; }

    /// <summary>Erzeugt einen Installationskandidaten.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="installationId">Die numerische Installations-Id.</param>
    /// <returns>Den Kandidaten.</returns>
    public static GitHubStatisticsCredential Installation(Guid connectionId, long installationId)
    {
        return new GitHubStatisticsCredential(GitHubRepositoryStatisticsCredentialKind.Installation, connectionId, installationId, null);
    }

    /// <summary>Erzeugt den PAT-Kandidaten.</summary>
    /// <param name="normalizedToken">Das normalisierte persönliche Zugriffstoken.</param>
    /// <returns>Den Kandidaten.</returns>
    public static GitHubStatisticsCredential Pat(string normalizedToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedToken);
        return new GitHubStatisticsCredential(GitHubRepositoryStatisticsCredentialKind.Pat, null, null, normalizedToken);
    }

    /// <summary>Erzeugt den anonymen Kandidaten (nachweislich ohne Authorization-Header).</summary>
    /// <returns>Den Kandidaten.</returns>
    public static GitHubStatisticsCredential Anonymous()
    {
        return new GitHubStatisticsCredential(GitHubRepositoryStatisticsCredentialKind.Anonymous, null, null, null);
    }
}
