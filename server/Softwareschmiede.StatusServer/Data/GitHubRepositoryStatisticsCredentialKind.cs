namespace Softwareschmiede.StatusServer.Data;

/// <summary>Art der für einen Scan gewählten Credential-Identität (ohne Tokenmaterial).</summary>
public enum GitHubRepositoryStatisticsCredentialKind
{
    /// <summary>Ein Installationstoken einer verwalteten GitHub-App-Installation.</summary>
    Installation,

    /// <summary>Das normalisierte persönliche Zugriffstoken aus <c>GitHub:Token</c>.</summary>
    Pat,

    /// <summary>Anonymer öffentlicher Zugriff ohne Authorization-Header.</summary>
    Anonymous,
}
