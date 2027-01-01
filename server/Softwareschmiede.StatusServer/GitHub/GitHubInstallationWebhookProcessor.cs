using System.Text.Json;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Reaktive Auswertung der GitHub-Webhooks <c>installation</c> und
/// <c>installation_repositories</c>: Aktualisiert die persistente
/// Installation↔Repository-Zuordnung zeitnah zum Ereignis. Die Verarbeitung ist
/// bewusst defensiv — unvollständige oder unbekannte Payloads werden ignoriert statt
/// einen Fehler zu werfen, weil der periodische API-Abgleich als Korrektiv jeden
/// verpassten Zustand nachzieht und der rohe Zustellbeleg ohnehin dauerhaft vorliegt.</summary>
public sealed class GitHubInstallationWebhookProcessor
{
    /// <summary>Der Ereignistyp der Installations-Webhooks.</summary>
    public const string InstallationEventType = "installation";

    /// <summary>Der Ereignistyp der Installations-Repository-Webhooks.</summary>
    public const string InstallationRepositoriesEventType = "installation_repositories";

    private readonly GitHubAppInstallationStore _store;
    private readonly ILogger<GitHubInstallationWebhookProcessor> _logger;

    /// <summary>Erstellt den Verarbeiter.</summary>
    /// <param name="store">Der Zuordnungs-Speicher.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubInstallationWebhookProcessor(
        GitHubAppInstallationStore store,
        ILogger<GitHubInstallationWebhookProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _logger = logger;
    }

    /// <summary>Ob ein Ereignistyp grundsätzlich von diesem Verarbeiter behandelt wird.</summary>
    /// <param name="eventType">Der Ereignistyp aus <c>X-GitHub-Event</c>.</param>
    /// <returns><see langword="true"/> für <c>installation</c> und <c>installation_repositories</c>.</returns>
    public static bool HandlesEventType(string? eventType)
        => string.Equals(eventType, InstallationEventType, StringComparison.Ordinal)
            || string.Equals(eventType, InstallationRepositoriesEventType, StringComparison.Ordinal);

    /// <summary>Wertet eine rohe Webhook-Payload aus und aktualisiert die Zuordnung.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="eventType">Der Ereignistyp aus <c>X-GitHub-Event</c>.</param>
    /// <param name="rawPayload">Der exakte rohe Request-Body.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das Verarbeitungsergebnis.</returns>
    public async Task<GitHubInstallationWebhookProcessingResult> ProcessAsync(
        Guid connectionId,
        string eventType,
        byte[] rawPayload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rawPayload);
        if (!HandlesEventType(eventType))
            return new GitHubInstallationWebhookProcessingResult(
                GitHubInstallationWebhookProcessingOutcome.Ignored,
                "Ereignistyp wird nicht behandelt.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawPayload);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(
                ex,
                "Installations-Webhook der Anbindung {ConnectionId} verworfen: ungültiges JSON.",
                connectionId);
            return new GitHubInstallationWebhookProcessingResult(
                GitHubInstallationWebhookProcessingOutcome.Ignored,
                "Ungültiges JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Ignored("Die Payload ist kein JSON-Objekt.");

            var action = root.TryGetProperty("action", out var actionElement)
                ? actionElement.GetString() ?? string.Empty
                : string.Empty;

            if (!TryReadInstallation(root, out var installationId, out var accountLogin, out var accountType))
            {
                _logger.LogWarning(
                    "Installations-Webhook der Anbindung {ConnectionId} verworfen: keine lesbare Installations-Id (Aktion {Action}, Ereignis {EventType}).",
                    connectionId,
                    action,
                    eventType);
                return Ignored("Keine lesbare Installations-Id.");
            }

            if (string.Equals(eventType, InstallationEventType, StringComparison.Ordinal))
            {
                return await ProcessInstallationEventAsync(
                        connectionId, action, installationId, accountLogin, accountType, root, cancellationToken)
                    .ConfigureAwait(false);
            }

            return await ProcessInstallationRepositoriesEventAsync(
                    connectionId, action, installationId, accountLogin, accountType, root, cancellationToken)
                .ConfigureAwait(false);
        }

        GitHubInstallationWebhookProcessingResult Ignored(string reason)
            => new(GitHubInstallationWebhookProcessingOutcome.Ignored, reason);
    }

    private async Task<GitHubInstallationWebhookProcessingResult> ProcessInstallationEventAsync(
        Guid connectionId,
        string action,
        long installationId,
        string? accountLogin,
        string? accountType,
        JsonElement root,
        CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "created":
                {
                    await _store.UpsertInstallationAsync(
                            connectionId, installationId, accountLogin, accountType, cancellationToken)
                        .ConfigureAwait(false);
                    var repositories = ReadRepositories(root, "repositories");
                    var added = await _store.AddRepositoriesAsync(
                            connectionId, installationId, repositories, cancellationToken)
                        .ConfigureAwait(false);
                    _logger.LogInformation(
                        "Installation {InstallationId} der Anbindung {ConnectionId} erkannt: {RepositoryCount} Repositories zugeordnet (Konto {AccountLogin}).",
                        installationId,
                        connectionId,
                        added,
                        accountLogin ?? "?");
                    return new GitHubInstallationWebhookProcessingResult(
                        GitHubInstallationWebhookProcessingOutcome.InstallationUpserted,
                        $"Installation angelegt/aktualisiert, {added} Repositories zugeordnet.");
                }

            case "deleted":
                {
                    var removed = await _store.RemoveInstallationAsync(connectionId, installationId, cancellationToken)
                        .ConfigureAwait(false);
                    _logger.LogInformation(
                        "Installation {InstallationId} der Anbindung {ConnectionId} entfernt (vorher vorhanden: {WasPresent}).",
                        installationId,
                        connectionId,
                        removed);
                    return new GitHubInstallationWebhookProcessingResult(
                        GitHubInstallationWebhookProcessingOutcome.InstallationRemoved,
                        removed ? "Installation entfernt." : "Installation war nicht vorhanden.");
                }

            // suspend/unsuspend/new_permissions_accepted ändern die Repository-Zuordnung
            // nicht — die Repositories bleiben installiert. Der periodische Abgleich
            // korrigiert etwaige Abweichungen.
            default:
                return new GitHubInstallationWebhookProcessingResult(
                    GitHubInstallationWebhookProcessingOutcome.Ignored,
                    $"Aktion \"{action}\" erfordert keine Zuordnungsänderung.");
        }
    }

    private async Task<GitHubInstallationWebhookProcessingResult> ProcessInstallationRepositoriesEventAsync(
        Guid connectionId,
        string action,
        long installationId,
        string? accountLogin,
        string? accountType,
        JsonElement root,
        CancellationToken cancellationToken)
    {
        switch (action)
        {
            case "added":
                {
                    // Die Installation kann durch einen verpassten created-Webhook noch
                    // fehlen — sie wird daher vorsorglich angelegt/bestätigt.
                    await _store.UpsertInstallationAsync(
                            connectionId, installationId, accountLogin, accountType, cancellationToken)
                        .ConfigureAwait(false);
                    var added = await _store.AddRepositoriesAsync(
                            connectionId, installationId, ReadRepositories(root, "repositories_added"), cancellationToken)
                        .ConfigureAwait(false);
                    _logger.LogInformation(
                        "Installation {InstallationId} der Anbindung {ConnectionId}: {AddedCount} Repositories hinzugefügt.",
                        installationId,
                        connectionId,
                        added);
                    return new GitHubInstallationWebhookProcessingResult(
                        GitHubInstallationWebhookProcessingOutcome.RepositoriesUpdated,
                        $"{added} Repositories hinzugefügt.");
                }

            case "removed":
                {
                    var removed = await _store.RemoveRepositoriesAsync(
                            connectionId,
                            installationId,
                            ReadRepositoryIds(root, "repositories_removed"),
                            cancellationToken)
                        .ConfigureAwait(false);
                    _logger.LogInformation(
                        "Installation {InstallationId} der Anbindung {ConnectionId}: {RemovedCount} Repositories entfernt.",
                        installationId,
                        connectionId,
                        removed);
                    return new GitHubInstallationWebhookProcessingResult(
                        GitHubInstallationWebhookProcessingOutcome.RepositoriesUpdated,
                        $"{removed} Repositories entfernt.");
                }

            default:
                return new GitHubInstallationWebhookProcessingResult(
                    GitHubInstallationWebhookProcessingOutcome.Ignored,
                    $"Aktion \"{action}\" erfordert keine Zuordnungsänderung.");
        }
    }

    private static bool TryReadInstallation(
        JsonElement root,
        out long installationId,
        out string? accountLogin,
        out string? accountType)
    {
        installationId = 0;
        accountLogin = null;
        accountType = null;
        if (!root.TryGetProperty("installation", out var installation)
            || installation.ValueKind != JsonValueKind.Object
            || !installation.TryGetProperty("id", out var idElement)
            || idElement.ValueKind != JsonValueKind.Number
            || !idElement.TryGetInt64(out installationId)
            || installationId <= 0)
        {
            return false;
        }

        if (installation.TryGetProperty("account", out var account)
            && account.ValueKind == JsonValueKind.Object)
        {
            if (account.TryGetProperty("login", out var login) && login.ValueKind == JsonValueKind.String)
                accountLogin = login.GetString();
            if (account.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
                accountType = type.GetString();
        }

        return true;
    }

    private static IReadOnlyList<GitHubInstallationRepositoryInfo> ReadRepositories(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
            return Array.Empty<GitHubInstallationRepositoryInfo>();

        var result = new List<GitHubInstallationRepositoryInfo>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.Number
                || !idElement.TryGetInt64(out var repositoryId)
                || repositoryId <= 0)
            {
                continue;
            }

            var fullName = element.TryGetProperty("full_name", out var nameElement)
                && nameElement.ValueKind == JsonValueKind.String
                    ? nameElement.GetString()
                    : null;
            if (string.IsNullOrWhiteSpace(fullName))
                continue;

            result.Add(new GitHubInstallationRepositoryInfo(repositoryId, fullName));
        }

        return result;
    }

    private static IReadOnlyList<long> ReadRepositoryIds(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
            return Array.Empty<long>();

        var result = new List<long>();
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("id", out var idElement)
                && idElement.ValueKind == JsonValueKind.Number
                && idElement.TryGetInt64(out var repositoryId)
                && repositoryId > 0)
            {
                result.Add(repositoryId);
            }
        }

        return result;
    }
}

/// <summary>Ergebnis der Verarbeitung eines Installations-Webhooks.</summary>
/// <param name="Outcome">Der Ausgang.</param>
/// <param name="Detail">Eine kurze Diagnosebeschreibung.</param>
public sealed record GitHubInstallationWebhookProcessingResult(
    GitHubInstallationWebhookProcessingOutcome Outcome,
    string Detail);

/// <summary>Ausgang der Verarbeitung eines Installations-Webhooks.</summary>
public enum GitHubInstallationWebhookProcessingOutcome
{
    /// <summary>Die Payload wurde ignoriert (unbekannt, unvollständig oder ohne Wirkung).</summary>
    Ignored,

    /// <summary>Eine Installation wurde angelegt oder aktualisiert.</summary>
    InstallationUpserted,

    /// <summary>Eine Installation wurde entfernt.</summary>
    InstallationRemoved,

    /// <summary>Die Repository-Zuordnung einer Installation wurde verändert.</summary>
    RepositoriesUpdated,
}
