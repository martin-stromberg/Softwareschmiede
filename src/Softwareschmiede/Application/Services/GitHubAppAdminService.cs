using System.Net;
using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Application.Services;

/// <summary>Fachdienst der WPF-Anwendung für die GitHub-App-Admin-API des Status-Servers.
/// Er löst die bereits konfigurierte Remote-Status-Verbindung inklusive Relay-Token auf,
/// besitzt aber keine eigene Serverlogik und speichert keine GitHub-App-Geheimnisse lokal.</summary>
public interface IGitHubAppAdminService
{
    /// <summary>Lädt den aggregierten Vollständigkeitsstatus der GitHub-App-Anbindungen.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das benutzerfreundlich behandelbare Ergebnis.</returns>
    Task<GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>> GetStatusAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Lädt die nicht geheime Migrationsdiagnose der GitHub-App-Anbindungen.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das benutzerfreundlich behandelbare Ergebnis.</returns>
    Task<GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>> GetMigrationDiagnosticsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Übermittelt eine vollständige Anbindung an den Server. Bei genau einer vorhandenen
    /// Anbindung wird diese ersetzt; bei mehreren wird eine namensgleiche Anbindung ersetzt,
    /// andernfalls wird eine neue Anbindung angelegt.</summary>
    /// <param name="input">Name, App-ID und die beiden nur flüchtig gehaltenen Geheimnisse.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die gespeicherte Anbindung ohne Geheimnisse samt ihrer Webhook-URL oder ein verständlicher Fehler.</returns>
    Task<GitHubAppAdminResult<GitHubAppAdminSavedConnection>> SaveConnectionAsync(
        GitHubAppAdminConnectionInput input,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IGitHubAppAdminService"/>
public sealed class GitHubAppAdminService : IGitHubAppAdminService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private readonly GitHubAppAdminClient _client;
    private readonly AppSettingService _settingService;
    private readonly ICredentialStore _credentialStore;

    /// <summary>Erstellt den Fachdienst.</summary>
    /// <param name="client">Der HTTP-Client der Admin-API.</param>
    /// <param name="settingService">Der App-Einstellungsdienst.</param>
    /// <param name="credentialStore">Der CredentialStore mit dem Relay-Token.</param>
    public GitHubAppAdminService(
        GitHubAppAdminClient client,
        AppSettingService settingService,
        ICredentialStore credentialStore)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(settingService);
        ArgumentNullException.ThrowIfNull(credentialStore);
        _client = client;
        _settingService = settingService;
        _credentialStore = credentialStore;
    }

    /// <inheritdoc/>
    public Task<GitHubAppAdminResult<GitHubAppAdminConnectionsStatus>> GetStatusAsync(
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            (connection, ct) => _client.GetStatusAsync(connection.ApiBaseUrl, connection.RelayToken, ct),
            cancellationToken);

    /// <inheritdoc/>
    public Task<GitHubAppAdminResult<GitHubAppAdminMigrationDiagnostics>> GetMigrationDiagnosticsAsync(
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            (connection, ct) => _client.GetMigrationDiagnosticsAsync(connection.ApiBaseUrl, connection.RelayToken, ct),
            cancellationToken);

    /// <inheritdoc/>
    public Task<GitHubAppAdminResult<GitHubAppAdminSavedConnection>> SaveConnectionAsync(
        GitHubAppAdminConnectionInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ExecuteAsync(
            async (connection, ct) =>
            {
                var connections = await _client.ListAsync(connection.ApiBaseUrl, connection.RelayToken, ct).ConfigureAwait(false);
                var trimmedName = input.Name.Trim();
                var existing = connections.Length == 1
                    ? connections[0]
                    : connections.FirstOrDefault(c => string.Equals(
                        c.Name,
                        trimmedName,
                        StringComparison.OrdinalIgnoreCase));

                var saved = existing is null
                    ? await _client.CreateAsync(connection.ApiBaseUrl, connection.RelayToken, input with { Name = trimmedName }, ct).ConfigureAwait(false)
                    : await _client.UpdateAsync(connection.ApiBaseUrl, connection.RelayToken, existing.Id, input with { Name = trimmedName }, ct).ConfigureAwait(false);
                var webhookUrl = new Uri(
                    connection.WebhookApiBaseUrl,
                    $"{saved.Id:D}/webhook");
                return new GitHubAppAdminSavedConnection(saved, webhookUrl);
            },
            cancellationToken);
    }

    private async Task<GitHubAppAdminResult<T>> ExecuteAsync<T>(
        Func<ConnectionContext, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var connection = await ResolveConnectionAsync(cancellationToken).ConfigureAwait(false);
        if (!connection.Success || connection.Value is null)
            return GitHubAppAdminResult<T>.Error(connection.ErrorKind, connection.ErrorMessage ?? "Die Remote-Status-Verbindung ist nicht eingerichtet.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            var value = await operation(connection.Value, timeout.Token)
                .ConfigureAwait(false);
            return GitHubAppAdminResult<T>.Ok(value);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ServerUnavailable<T>();
        }
        catch (HttpRequestException)
        {
            return ServerUnavailable<T>();
        }
        catch (GitHubAppAdminApiException ex)
        {
            var kind = ex.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => GitHubAppAdminErrorKind.Unauthorized,
                HttpStatusCode.BadRequest => GitHubAppAdminErrorKind.Validation,
                HttpStatusCode.NotFound => GitHubAppAdminErrorKind.Validation,
                >= HttpStatusCode.InternalServerError => GitHubAppAdminErrorKind.ServerUnavailable,
                _ => GitHubAppAdminErrorKind.Unexpected,
            };
            return GitHubAppAdminResult<T>.Error(kind, ex.Message);
        }
    }

    private async Task<GitHubAppAdminResult<ConnectionContext>> ResolveConnectionAsync(CancellationToken cancellationToken)
    {
        var enabled = await _settingService.GetRemoteStatusEnabledAsync(cancellationToken).ConfigureAwait(false);
        var url = await _settingService.GetRemoteStatusUrlAsync(cancellationToken).ConfigureAwait(false);
        var token = _credentialStore.GetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget);

        if (!enabled)
        {
            return GitHubAppAdminResult<ConnectionContext>.Error(
                GitHubAppAdminErrorKind.MissingRemoteConnection,
                "Die Status-Webseite ist nicht aktiviert. Aktivieren Sie zuerst die Remote-Übersicht und speichern Sie Server-URL und Relay-Token.");
        }

        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
        {
            return GitHubAppAdminResult<ConnectionContext>.Error(
                GitHubAppAdminErrorKind.MissingRemoteConnection,
                "Die Remote-Status-Verbindung ist unvollständig. Tragen Sie Server-URL und Relay-Token ein und speichern Sie die Einstellungen.");
        }

        if (!RemoteStatusUrlParser.TryCreateGitHubAppAdminApiBaseUrl(url, out var apiBaseUrl, out var urlError)
            || apiBaseUrl is null)
        {
            return GitHubAppAdminResult<ConnectionContext>.Error(
                GitHubAppAdminErrorKind.InvalidRemoteConnection,
                $"Die Server-URL der Remote-Übersicht ist ungültig: {urlError}");
        }

        if (!RemoteStatusUrlParser.TryCreateGitHubAppWebhookApiBaseUrl(url, out var webhookApiBaseUrl, out urlError)
            || webhookApiBaseUrl is null)
        {
            return GitHubAppAdminResult<ConnectionContext>.Error(
                GitHubAppAdminErrorKind.InvalidRemoteConnection,
                $"Die Server-URL der Remote-Übersicht ist ungültig: {urlError}");
        }

        return GitHubAppAdminResult<ConnectionContext>.Ok(new ConnectionContext(apiBaseUrl, webhookApiBaseUrl, token));
    }

    private static GitHubAppAdminResult<T> ServerUnavailable<T>()
        => GitHubAppAdminResult<T>.Error(
            GitHubAppAdminErrorKind.ServerUnavailable,
            "Der Status-Server ist nicht erreichbar. Prüfen Sie, ob der Server läuft und die Server-URL der Remote-Übersicht stimmt.");

    private sealed record ConnectionContext(Uri ApiBaseUrl, Uri WebhookApiBaseUrl, string RelayToken);
}
