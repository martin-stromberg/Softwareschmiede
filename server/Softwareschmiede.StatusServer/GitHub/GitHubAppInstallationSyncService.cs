namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Führt den vollständigen Abgleich der Installation↔Repository-Zuordnung über
/// die GitHub-App-API durch: Installationen und Repositories werden bei GitHub abgefragt
/// und der persistierte Bestand vollständig damit abgeglichen. Der Dienst korrigiert
/// verpasste Webhooks und Serverausfälle und ist bewusst scope-fähig eigenständig, damit
/// ihn sowohl der periodische Hintergrundabgleich als auch später die Reconciliation
/// (Schritt 8) wiederverwenden können.</summary>
public sealed class GitHubAppInstallationSyncService
{
    private readonly GitHubAppConnectionService _connections;
    private readonly GitHubAppInstallationApiClient _apiClient;
    private readonly GitHubAppInstallationStore _store;
    private readonly ILogger<GitHubAppInstallationSyncService> _logger;

    /// <summary>Erstellt den Abgleichsdienst.</summary>
    /// <param name="connections">Der Anbindungs-Verwaltungsservice.</param>
    /// <param name="apiClient">Der GitHub-App-Installations-API-Client.</param>
    /// <param name="store">Der Zuordnungs-Speicher.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubAppInstallationSyncService(
        GitHubAppConnectionService connections,
        GitHubAppInstallationApiClient apiClient,
        GitHubAppInstallationStore store,
        ILogger<GitHubAppInstallationSyncService> logger)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(apiClient);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);
        _connections = connections;
        _apiClient = apiClient;
        _store = store;
        _logger = logger;
    }

    /// <summary>Gleicht alle vollständig konfigurierten Anbindungen ab. Fehler einer
    /// einzelnen Anbindung werden protokolliert und stoppen die übrigen nicht.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Einzelergebnisse je Anbindung.</returns>
    public async Task<IReadOnlyList<GitHubInstallationSyncResult>> SyncAllAsync(
        CancellationToken cancellationToken = default)
    {
        var connections = await _connections.ListAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<GitHubInstallationSyncResult>(connections.Count);
        foreach (var connection in connections)
        {
            if (!connection.IsComplete)
            {
                _logger.LogWarning(
                    "Installationsabgleich übersprungen: Anbindung {ConnectionId} ({ConnectionName}) ist unvollständig.",
                    connection.Id,
                    connection.Name);
                results.Add(new GitHubInstallationSyncResult(
                    connection.Id, connection.Name, false, null, "Anbindung unvollständig."));
                continue;
            }

            results.Add(await SyncConnectionAsync(connection.Id, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>Gleicht eine einzelne Anbindung vollständig mit der GitHub-App-API ab.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das Ergebnis des Abgleichs.</returns>
    public async Task<GitHubInstallationSyncResult> SyncConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        var connection = await _connections.GetAsync(connectionId, cancellationToken).ConfigureAwait(false);
        var connectionName = connection?.Name ?? connectionId.ToString("N");
        try
        {
            var installations = await _apiClient.ListInstallationsAsync(connectionId, cancellationToken)
                .ConfigureAwait(false);
            var snapshot = new List<GitHubApiInstallationSnapshot>(installations.Count);
            foreach (var installation in installations)
            {
                var repositories = await _apiClient.ListInstallationRepositoriesAsync(
                        connectionId, installation.InstallationId, cancellationToken)
                    .ConfigureAwait(false);
                snapshot.Add(new GitHubApiInstallationSnapshot(
                    installation.InstallationId,
                    installation.AccountLogin,
                    installation.AccountType,
                    repositories));
            }

            var reconcile = await _store.ReconcileAsync(connectionId, snapshot, cancellationToken)
                .ConfigureAwait(false);
            _logger.LogInformation(
                "Installationsabgleich der Anbindung {ConnectionId} ({ConnectionName}): {InstallationCount} Installationen bei GitHub, +{InstallationsAdded}/-{InstallationsRemoved} Installationen, +{RepositoriesAdded}/-{RepositoriesRemoved} Repository-Zuordnungen.",
                connectionId,
                connectionName,
                installations.Count,
                reconcile.InstallationsAdded,
                reconcile.InstallationsRemoved,
                reconcile.RepositoriesAdded,
                reconcile.RepositoriesRemoved);
            return new GitHubInstallationSyncResult(connectionId, connectionName, true, reconcile, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Installationsabgleich der Anbindung {ConnectionId} ({ConnectionName}) fehlgeschlagen.",
                connectionId,
                connectionName);
            return new GitHubInstallationSyncResult(connectionId, connectionName, false, null, ex.Message);
        }
    }
}

/// <summary>Ergebnis des API-Abgleichs einer einzelnen Anbindung.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-Id.</param>
/// <param name="ConnectionName">Der Anzeigename der Anbindung.</param>
/// <param name="Succeeded">Ob der Abgleich erfolgreich war.</param>
/// <param name="Reconcile">Die Abgleichsstatistik, sofern erfolgreich.</param>
/// <param name="Error">Die Fehlerbeschreibung, sofern fehlgeschlagen.</param>
public sealed record GitHubInstallationSyncResult(
    Guid ConnectionId,
    string ConnectionName,
    bool Succeeded,
    GitHubInstallationReconcileResult? Reconcile,
    string? Error);
