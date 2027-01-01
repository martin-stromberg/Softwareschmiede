using System.Net;

namespace Softwareschmiede.Application.Services;

/// <summary>Transportdaten zum Anlegen oder vollständigen Ersetzen einer GitHub-App-Anbindung.</summary>
/// <param name="Name">Der Anzeigename der Anbindung.</param>
/// <param name="AppId">Die numerische GitHub-App-ID.</param>
/// <param name="PrivateKey">Der PEM-kodierte RSA-Private-Key.</param>
/// <param name="WebhookSecret">Das Webhook Secret.</param>
public sealed record GitHubAppAdminConnectionInput(
    string Name,
    long AppId,
    string PrivateKey,
    string WebhookSecret);

/// <summary>Nicht geheime Sicht auf eine serverseitige GitHub-App-Anbindung.</summary>
/// <param name="Id">Die serverseitige Anbindungs-ID.</param>
/// <param name="Name">Der Anzeigename.</param>
/// <param name="AppId">Die numerische GitHub-App-ID.</param>
/// <param name="CreatedUtc">Der Anlagezeitpunkt.</param>
/// <param name="UpdatedUtc">Der letzte Aktualisierungszeitpunkt.</param>
/// <param name="HasPrivateKey">Ob serverseitig ein lesbarer Private Key vorliegt.</param>
/// <param name="HasWebhookSecret">Ob serverseitig ein lesbares Webhook Secret vorliegt.</param>
/// <param name="IsComplete">Ob alle erforderlichen Anbindungsdaten vollständig vorliegen.</param>
public sealed record GitHubAppAdminConnectionSummary(
    Guid Id,
    string Name,
    long AppId,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    bool HasPrivateKey,
    bool HasWebhookSecret,
    bool IsComplete);

/// <summary>Ergebnis einer erfolgreich gespeicherten GitHub-App-Anbindung.</summary>
/// <param name="Connection">Die gespeicherte Anbindung ohne Geheimnisse.</param>
/// <param name="WebhookUrl">Die vollständige öffentliche Webhook-URL dieser Anbindung.</param>
public sealed record GitHubAppAdminSavedConnection(
    GitHubAppAdminConnectionSummary Connection,
    Uri WebhookUrl);

/// <summary>Aggregierter Vollständigkeitsstatus aller serverseitigen GitHub-App-Anbindungen.</summary>
/// <param name="TotalCount">Anzahl aller Anbindungen.</param>
/// <param name="CompleteCount">Anzahl vollständiger Anbindungen.</param>
/// <param name="IncompleteCount">Anzahl unvollständiger Anbindungen.</param>
/// <param name="IsComplete">Ob mindestens eine Anbindung existiert und alle vollständig sind.</param>
/// <param name="Connections">Die nicht geheimen Anbindungsdaten samt Einzelstatus.</param>
public sealed record GitHubAppAdminConnectionsStatus(
    int TotalCount,
    int CompleteCount,
    int IncompleteCount,
    bool IsComplete,
    GitHubAppAdminConnectionSummary[] Connections);

/// <summary>Nicht geheime Migrationsdiagnose aller serverseitigen GitHub-App-Anbindungen.</summary>
/// <param name="Connections">Die Diagnose je Anbindung.</param>
/// <param name="ManualSteps">Beschreibung des manuellen Migrationswegs in GitHub.</param>
public sealed record GitHubAppAdminMigrationDiagnostics(
    GitHubAppAdminConnectionMigrationDiagnostics[] Connections,
    string[] ManualSteps);

/// <summary>Migrationsdiagnose einer einzelnen GitHub-App-Anbindung.</summary>
/// <param name="ConnectionId">Die serverseitige Anbindungs-ID.</param>
/// <param name="Name">Der Anzeigename.</param>
/// <param name="AppId">Die numerische GitHub-App-ID.</param>
/// <param name="IsConfigured">Ob die serverseitige Anbindung vollständig konfiguriert ist.</param>
/// <param name="Slug">Der von GitHub gemeldete App-Slug.</param>
/// <param name="MetadataError">Fehler der Metadatenanfrage, falls sie nicht ausgewertet werden konnte.</param>
/// <param name="RequiresMigration">Ob mindestens eine Zielereignisart nicht zustellfähig ist.</param>
/// <param name="EventTypes">Die Diagnose je Zielereignisart.</param>
public sealed record GitHubAppAdminConnectionMigrationDiagnostics(
    Guid ConnectionId,
    string Name,
    long AppId,
    bool IsConfigured,
    string? Slug,
    string? MetadataError,
    bool RequiresMigration,
    GitHubAppAdminMigrationEventTypeState[] EventTypes);

/// <summary>Diagnose einer GitHub-Webhookereignisart.</summary>
/// <param name="EventType">Der GitHub-Webhookereignisname.</param>
/// <param name="CanDeliver">Ob die Ereignisart nachweisbar oder beobachtet zustellfähig ist.</param>
/// <param name="HasRequiredPermission">Ob die benötigte Berechtigung registriert ist.</param>
/// <param name="IsWebhookSubscribed">Ob das Webhook-Ereignis registriert ist.</param>
/// <param name="Observed">Ob bereits eine Zustellung beobachtet wurde.</param>
/// <param name="MissingRequirements">Konkret benannte fehlende Berechtigungen und Abonnements.</param>
public sealed record GitHubAppAdminMigrationEventTypeState(
    string EventType,
    bool CanDeliver,
    bool? HasRequiredPermission,
    bool? IsWebhookSubscribed,
    bool Observed,
    string[] MissingRequirements);

/// <summary>Fehlerart eines Admin-API-Vorgangs für benutzerfreundliche Behandlung in der Oberfläche.</summary>
public enum GitHubAppAdminErrorKind
{
    /// <summary>Kein Fehler.</summary>
    None,

    /// <summary>Die Remote-Status-Verbindung ist deaktiviert oder unvollständig konfiguriert.</summary>
    MissingRemoteConnection,

    /// <summary>Die konfigurierte Server-URL ist ungültig.</summary>
    InvalidRemoteConnection,

    /// <summary>Das Relay-Token fehlt oder wurde vom Server abgelehnt.</summary>
    Unauthorized,

    /// <summary>Die eingegebenen Anbindungsdaten wurden Client- oder Server-seitig abgelehnt.</summary>
    Validation,

    /// <summary>Der Status-Server ist nicht erreichbar oder die Anfrage lief in ein Timeout.</summary>
    ServerUnavailable,

    /// <summary>Unerwarteter Fehler.</summary>
    Unexpected,
}

/// <summary>Ergebnis eines Admin-API-Vorgangs ohne technische Ausnahme in der Oberfläche.</summary>
/// <typeparam name="T">Der Ergebniswert bei Erfolg.</typeparam>
/// <param name="Success">Ob der Vorgang erfolgreich war.</param>
/// <param name="Value">Der Ergebniswert bei Erfolg.</param>
/// <param name="ErrorKind">Die benutzerfreundlich behandelbare Fehlerart.</param>
/// <param name="ErrorMessage">Die verständliche Fehlermeldung.</param>
public sealed record GitHubAppAdminResult<T>(
    bool Success,
    T? Value,
    GitHubAppAdminErrorKind ErrorKind,
    string? ErrorMessage)
{
    /// <summary>Erzeugt ein erfolgreiches Ergebnis.</summary>
    /// <param name="value">Der Ergebniswert.</param>
    /// <returns>Das Erfolgsergebnis.</returns>
    public static GitHubAppAdminResult<T> Ok(T value)
        => new(true, value, GitHubAppAdminErrorKind.None, null);

    /// <summary>Erzeugt ein Fehlerergebnis.</summary>
    /// <param name="kind">Die Fehlerart.</param>
    /// <param name="message">Die verständliche Fehlermeldung.</param>
    /// <returns>Das Fehlerergebnis.</returns>
    public static GitHubAppAdminResult<T> Error(GitHubAppAdminErrorKind kind, string message)
        => new(false, default, kind, message);
}

/// <summary>Ausnahme für eine fachlich oder technisch abgelehnte Antwort der Admin-API.</summary>
public sealed class GitHubAppAdminApiException : Exception
{
    /// <summary>Erstellt die Ausnahme.</summary>
    /// <param name="statusCode">Der HTTP-Statuscode der Admin-API.</param>
    /// <param name="message">Die verständliche Fehlermeldung.</param>
    /// <param name="serverDetail">Optionaler Detailtext der Server-Antwort.</param>
    public GitHubAppAdminApiException(HttpStatusCode statusCode, string message, string? serverDetail = null)
        : base(message)
    {
        StatusCode = statusCode;
        ServerDetail = serverDetail;
    }

    /// <summary>Der HTTP-Statuscode der Admin-API.</summary>
    public HttpStatusCode StatusCode { get; }

    /// <summary>Optionaler Detailtext der Server-Antwort.</summary>
    public string? ServerDetail { get; }
}
