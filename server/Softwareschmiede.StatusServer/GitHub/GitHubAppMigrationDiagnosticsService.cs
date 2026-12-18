using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Erstellt die nicht geheime Migrationsdiagnose verwalteter GitHub Apps.
/// Sie verknüpft die App-Registrierungsmetadaten (Berechtigungen und abonnierte
/// Webhook-Ereignisse) mit den bereits tatsächlich beobachteten Ereignisarten der
/// eingehenden Webhooks und benennt die Abweichungen von der Zielkonfiguration.</summary>
public sealed class GitHubAppMigrationDiagnosticsService
{
    private static readonly CapabilityTarget[] Targets =
    [
        new("issues", "issues", "Issues (read)", "Issues", "issues"),
        new("issue_comment", "issues", "Issues (read)", "Issue comments", "issue_comment"),
        new("pull_request", "pull_requests", "Pull requests (read)", "Pull requests", "pull_request"),
        new("pull_request_review", "pull_requests", "Pull requests (read)", "Pull request reviews", "pull_request_review"),
        new("pull_request_review_comment", "pull_requests", "Pull requests (read)", "Pull request review comments", "pull_request_review_comment"),
        new("dependabot_alert", "vulnerability_alerts", "Dependabot alerts (read)", "Dependabot alerts", "dependabot_alert"),
        new("workflow_run", "actions", "Actions (read)", "Workflow runs", "workflow_run"),
    ];

    private static readonly string[] DefaultManualSteps =
    [
        "Die GitHub-App-Registrierung unter den Entwicklereinstellungen ihres Besitzers öffnen.",
        "Die unten genannten Repository-Berechtigungen auf mindestens Lesen (Read) setzen.",
        "Die unten genannten Webhook-Ereignisse zusätzlich abonnieren.",
        "Die Registrierung speichern und etwaige ausstehende Berechtigungsanfragen der Installationen genehmigen.",
    ];

    private readonly StatusServerDbContext _db;
    private readonly GitHubAppConnectionService _connectionService;
    private readonly GitHubAppInstallationApiClient _apiClient;

    /// <summary>Erstellt den Diagnose-Service.</summary>
    /// <param name="db">Der Datenbankkontext für bereits beobachtete Webhook-Zustellungen.</param>
    /// <param name="connectionService">Der Anbindungsdienst mit nicht geheimen Metadaten.</param>
    /// <param name="apiClient">Der GitHub-App-API-Client für Registrierungsmetadaten.</param>
    public GitHubAppMigrationDiagnosticsService(
        StatusServerDbContext db,
        GitHubAppConnectionService connectionService,
        GitHubAppInstallationApiClient apiClient)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(connectionService);
        ArgumentNullException.ThrowIfNull(apiClient);
        _db = db;
        _connectionService = connectionService;
        _apiClient = apiClient;
    }

    /// <summary>Erstellt die Diagnose aller Anbindungen. Die Metadaten werden live bei GitHub
    /// angefragt; ist GitHub oder eine unvollständige Anbindung nicht erreichbar, bleibt die
    /// Diagnose verfügbar und kennzeichnet die Metadatenanfrage als fehlgeschlagen.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die vollständige, nicht geheime Migrationsdiagnose.</returns>
    public async Task<GitHubAppMigrationDiagnostics> GetDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        var connections = await _connectionService.ListAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<GitHubAppConnectionMigrationDiagnostics>(connections.Count);
        foreach (var connection in connections)
            result.Add(await GetConnectionDiagnosticsAsync(connection, cancellationToken).ConfigureAwait(false));

        return new GitHubAppMigrationDiagnostics(result, DefaultManualSteps);
    }

    private async Task<GitHubAppConnectionMigrationDiagnostics> GetConnectionDiagnosticsAsync(
        GitHubAppConnectionSummary connection,
        CancellationToken cancellationToken)
    {
        var observed = await _db.GitHubWebhookDeliveries
            .Where(delivery => delivery.ConnectionId == connection.Id)
            .Select(delivery => delivery.EventType)
            .Distinct()
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        var observedSet = new HashSet<string>(observed, StringComparer.OrdinalIgnoreCase);

        GitHubApiAppMetadata? metadata = null;
        string? metadataError = null;
        if (connection.IsComplete)
        {
            try
            {
                metadata = await _apiClient.GetAppMetadataAsync(connection.Id, cancellationToken).ConfigureAwait(false);
            }
            catch (GitHubAppInstallationApiException ex)
            {
                metadataError = ex.Message;
            }
        }

        var eventTypes = new List<GitHubAppMigrationEventTypeState>(Targets.Length);
        foreach (var target in Targets)
        {
            bool? hasPermission = metadata is null
                ? null
                : metadata.Permissions.TryGetValue(target.PermissionKey, out var access)
                    && !string.Equals(access, "none", StringComparison.OrdinalIgnoreCase);
            bool? isSubscribed = metadata is null
                ? null
                : metadata.Events.Contains(target.WebhookEvent, StringComparer.OrdinalIgnoreCase);
            var observedHere = observedSet.Contains(target.WebhookEvent);
            var missing = new List<string>();
            if (metadata is null && !observedHere)
                missing.Add("Nachweis der GitHub-App-Registrierungsmetadaten");
            if (hasPermission == false)
                missing.Add($"Repository-Berechtigung {target.PermissionLabel}");
            if (isSubscribed == false && !observedHere)
                missing.Add($"Webhook-Abonnement {target.WebhookEventLabel}");

            // Ein bereits beobachtetes Ereignis beweist die funktionierende Zustellung. Ohne
            // Beobachtung müssen sowohl Berechtigung als auch Abonnement nachweisbar konfiguriert sein.
            var canDeliver = observedHere || (hasPermission == true && isSubscribed == true);
            eventTypes.Add(new GitHubAppMigrationEventTypeState(
                target.WebhookEvent,
                canDeliver,
                hasPermission,
                isSubscribed,
                observedHere,
                missing));
        }

        var requiresMigration = eventTypes.Any(state => !state.CanDeliver);
        return new GitHubAppConnectionMigrationDiagnostics(
            connection.Id,
            connection.Name,
            connection.AppId,
            connection.IsComplete,
            metadata?.Slug,
            metadataError,
            requiresMigration,
            eventTypes);
    }

    private sealed record CapabilityTarget(
        string CapabilityKey,
        string PermissionKey,
        string PermissionLabel,
        string WebhookEventLabel,
        string WebhookEvent);
}

/// <summary>Gesamte Migrationsdiagnose der verwalteten GitHub-App-Anbindungen.</summary>
/// <param name="Connections">Die Diagnose je Anbindung.</param>
/// <param name="ManualSteps">Beschreibung des manuellen Migrationswegs in GitHub.</param>
public sealed record GitHubAppMigrationDiagnostics(
    IReadOnlyList<GitHubAppConnectionMigrationDiagnostics> Connections,
    IReadOnlyList<string> ManualSteps);

/// <summary>Diagnose einer einzelnen GitHub-App-Anbindung.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-Id.</param>
/// <param name="Name">Der Anzeigename.</param>
/// <param name="AppId">Die numerische GitHub-App-Id.</param>
/// <param name="IsConfigured">Ob Name, App-Id und beide Geheimnisse serverseitig vollständig sind.</param>
/// <param name="Slug">Der von GitHub gemeldete App-Slug.</param>
/// <param name="MetadataError">Fehler der Metadatenanfrage, falls sie nicht ausgewertet werden konnte.</param>
/// <param name="RequiresMigration">Ob mindestens eine Zielereignisart nicht zustellfähig ist.</param>
/// <param name="EventTypes">Die Diagnose je Zielereignisart.</param>
public sealed record GitHubAppConnectionMigrationDiagnostics(
    Guid ConnectionId,
    string Name,
    long AppId,
    bool IsConfigured,
    string? Slug,
    string? MetadataError,
    bool RequiresMigration,
    IReadOnlyList<GitHubAppMigrationEventTypeState> EventTypes);

/// <summary>Zustellfähigkeit einer GitHub-Webhookereignisart im Vergleich zur Zielkonfiguration.</summary>
/// <param name="EventType">Der GitHub-Webhookereignisname.</param>
/// <param name="CanDeliver">Ob die Ereignisart nachweisbar oder beobachtet zustellfähig ist.</param>
/// <param name="HasRequiredPermission">Ob die benötigte Repository-Berechtigung registriert ist.</param>
/// <param name="IsWebhookSubscribed">Ob das Webhook-Ereignis registriert ist.</param>
/// <param name="Observed">Ob mindestens eine Zustellung dieser Art serverseitig beobachtet wurde.</param>
/// <param name="MissingRequirements">Konkret benannte fehlende Berechtigungen und Webhook-Abonnements.</param>
public sealed record GitHubAppMigrationEventTypeState(
    string EventType,
    bool CanDeliver,
    bool? HasRequiredPermission,
    bool? IsWebhookSubscribed,
    bool Observed,
    IReadOnlyList<string> MissingRequirements);
