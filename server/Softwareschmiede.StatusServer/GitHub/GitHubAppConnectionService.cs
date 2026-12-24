using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Verwaltet die nicht geheimen Metadaten von GitHub-App-Anbindungen in der
/// regulären Datenbank und ihre Geheimnisse im geschützten SecretStorage. Mehrere
/// Anbindungen — auch mit derselben GitHub-App-Id — sind über die serverseitige
/// Anbindungs-Id eindeutig unterscheidbar.</summary>
public sealed class GitHubAppConnectionService
{
    /// <summary>Maximale Länge des Anzeigenamens.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Maximale Länge des übergebenen PEM-Private-Keys.</summary>
    public const int MaxPrivateKeyLength = 20_000;

    /// <summary>Maximale Länge des Webhook-Secrets.</summary>
    public const int MaxWebhookSecretLength = 500;

    private readonly StatusServerDbContext _db;
    private readonly ProtectedSecretStorage _secretStorage;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Verwaltungs-Service.</summary>
    /// <param name="db">Der reguläre Datenbankkontext für nicht geheime Metadaten.</param>
    /// <param name="secretStorage">Der geschützte SecretStorage für Private Key und Webhook Secret.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public GitHubAppConnectionService(
        StatusServerDbContext db,
        ProtectedSecretStorage secretStorage,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(secretStorage);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _secretStorage = secretStorage;
        _timeProvider = timeProvider;
    }

    /// <summary>Zählt eine am Eingang wegen ungültiger Signatur/Secret abgelehnte
    /// Webhook-Zustellung (HTTP 401) je Anbindung persistent hoch. GitHub wiederholt
    /// solche Zustellungen nicht — der Zähler macht den endgültigen Verlust ohne
    /// Log-Lektüre in der Fehlersicht sichtbar.</summary>
    /// <param name="id">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    public async Task RecordWebhookRejectionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // Atomares SQL-Inkrement statt Read-Modify-Write: Gleichzeitige Ablehnungen
        // desselben Eingangs (Scanner-Cluster, GitHub-Wiederholungsversuche mehrerer
        // Zustellungen) dürfen sich das Hochzählen nicht wechselseitig verlieren —
        // der Zähler soll exakt sein, nicht „mindestens so viele". Die Zeitspalte
        // liegt im Unix-ms-Speicherformat des Kontexts.
        var nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        await _db.Database.ExecuteSqlAsync($"""
            UPDATE "GitHubAppConnections"
            SET "RejectedWebhookDeliveryCount" = "RejectedWebhookDeliveryCount" + 1,
                "LastRejectedWebhookUtc" = {nowMs}
            WHERE "Id" = {id}
            """, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Listet die Webhook-Ablehnungszustände aller Anbindungen für die Fehlersicht.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Ablehnungszustände, sortiert nach Name und Id.</returns>
    public async Task<IReadOnlyList<GitHubAppWebhookRejectionState>> ListWebhookRejectionStatesAsync(
        CancellationToken cancellationToken = default)
    {
        var entities = await _db.GitHubAppConnections
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return entities
            .Select(e => new GitHubAppWebhookRejectionState(
                e.Id, e.Name, e.RejectedWebhookDeliveryCount, e.LastRejectedWebhookUtc))
            .ToList();
    }

    /// <summary>Listet alle Anbindungen inklusive Vollständigkeitsstatus, ohne Geheimnisse zurückzugeben.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anbindungen, sortiert nach Name und Id.</returns>
    public async Task<IReadOnlyList<GitHubAppConnectionSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        var entities = await _db.GitHubAppConnections
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var result = new List<GitHubAppConnectionSummary>(entities.Count);
        foreach (var entity in entities)
            result.Add(await ToSummaryAsync(entity, cancellationToken).ConfigureAwait(false));
        return result;
    }

    /// <summary>Liefert eine Anbindung inklusive Vollständigkeitsstatus, ohne Geheimnisse zurückzugeben.</summary>
    /// <param name="id">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anbindung oder <see langword="null"/>.</returns>
    public async Task<GitHubAppConnectionSummary?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await FindEntityAsync(id, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : await ToSummaryAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Legt eine neue Anbindung an.</summary>
    /// <param name="input">Name, App-Id und die beiden Geheimnisse.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die angelegte Anbindung ohne Geheimnisinhalte.</returns>
    public async Task<GitHubAppConnectionSummary> CreateAsync(
        GitHubAppConnectionInput input,
        CancellationToken cancellationToken = default)
    {
        ValidateInput(input);
        var now = _timeProvider.GetUtcNow();
        var entity = new GitHubAppConnection
        {
            Id = Guid.NewGuid(),
            Name = input.Name.Trim(),
            AppId = input.AppId,
            CreatedUtc = now,
            UpdatedUtc = now,
        };

        _db.GitHubAppConnections.Add(entity);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteSecretsAsync(entity.Id, input, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _db.GitHubAppConnections.Remove(entity);
            await _db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            await _secretStorage.DeleteSecretsAsync(SecretKeys(entity.Id), CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return await ToSummaryAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Aktualisiert eine vorhandene Anbindung vollständig. Private Key und
    /// Webhook Secret werden dabei atomar im SecretStorage ersetzt.</summary>
    /// <param name="id">Die serverseitige Anbindungs-Id.</param>
    /// <param name="input">Die neuen Daten.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die aktualisierte Anbindung oder <see langword="null"/>, wenn sie nicht existiert.</returns>
    public async Task<GitHubAppConnectionSummary?> UpdateAsync(
        Guid id,
        GitHubAppConnectionInput input,
        CancellationToken cancellationToken = default)
    {
        ValidateInput(input);
        var entity = await FindEntityAsync(id, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        var previousPrivateKey = await _secretStorage
            .GetSecretAsync(PrivateKeySecretKey(id), cancellationToken)
            .ConfigureAwait(false);
        var previousWebhookSecret = await _secretStorage
            .GetSecretAsync(WebhookSecretSecretKey(id), cancellationToken)
            .ConfigureAwait(false);

        await WriteSecretsAsync(id, input, cancellationToken).ConfigureAwait(false);
        entity.Name = input.Name.Trim();
        entity.AppId = input.AppId;
        entity.UpdatedUtc = _timeProvider.GetUtcNow();
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Die beiden Speicher sind bewusst getrennt und können keine verteilte
            // Transaktion bilden. Bei einem Metadatenfehler wird daher der vorherige
            // Secret-Zustand best effort wiederhergestellt, damit Authentifizierung
            // und Metadaten nicht dauerhaft auseinanderlaufen.
            await RestoreSecretsAsync(id, previousPrivateKey, previousWebhookSecret, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }

        return await ToSummaryAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Entfernt eine Anbindung inklusive ihrer beiden Geheimnisse.</summary>
    /// <param name="id">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Anbindung existierte.</returns>
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await FindEntityAsync(id, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return false;

        var previousPrivateKey = await _secretStorage
            .GetSecretAsync(PrivateKeySecretKey(id), cancellationToken)
            .ConfigureAwait(false);
        var previousWebhookSecret = await _secretStorage
            .GetSecretAsync(WebhookSecretSecretKey(id), cancellationToken)
            .ConfigureAwait(false);

        await _secretStorage.DeleteSecretsAsync(SecretKeys(id), cancellationToken).ConfigureAwait(false);
        _db.GitHubAppConnections.Remove(entity);
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RestoreSecretsAsync(id, previousPrivateKey, previousWebhookSecret, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }

        return true;
    }

    /// <summary>Liefert den aggregierten Vollständigkeitsstatus aller Anbindungen,
    /// ohne Geheimnisinhalte zurückzugeben. Die integritätsgesicherte Lesbarkeit wird serverintern geprüft.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der Gesamtstatus.</returns>
    public async Task<GitHubAppConnectionsStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var connections = await ListAsync(cancellationToken).ConfigureAwait(false);
        var complete = connections.Count(c => c.IsComplete);
        return new GitHubAppConnectionsStatus(
            connections.Count,
            complete,
            connections.Count - complete,
            connections.Count > 0 && complete == connections.Count,
            connections);
    }

    /// <summary>Lädt App-Id und Private Key ausschließlich für serverinterne
    /// GitHub-Authentifizierungsvorgänge. Der Wert wird nicht über die Admin-API exponiert.</summary>
    /// <param name="id">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>App-Id und Private Key oder <see langword="null"/>, wenn die Anbindung unvollständig ist.</returns>
    public async Task<GitHubAppAuthenticationMaterial?> GetAuthenticationMaterialAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var entity = await FindEntityAsync(id, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return null;

        var privateKey = await _secretStorage.GetSecretAsync(PrivateKeySecretKey(id), cancellationToken).ConfigureAwait(false);
        return string.IsNullOrEmpty(privateKey)
            ? null
            : new GitHubAppAuthenticationMaterial(entity.AppId, privateKey);
    }

    /// <summary>Lädt das Webhook Secret ausschließlich für serverinterne
    /// Signaturprüfungen. Der Wert wird nicht über die Admin-API exponiert.</summary>
    /// <param name="id">Die serverseitige Anbindungs-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Das Webhook Secret oder <see langword="null"/>, wenn die Anbindung unvollständig ist.</returns>
    public async Task<string?> GetWebhookSecretAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await FindEntityAsync(id, cancellationToken).ConfigureAwait(false);
        return entity is null
            ? null
            : await _secretStorage.GetSecretAsync(WebhookSecretSecretKey(id), cancellationToken).ConfigureAwait(false);
    }

    private async Task<GitHubAppConnection?> FindEntityAsync(Guid id, CancellationToken cancellationToken)
        => await _db.GitHubAppConnections
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
            .ConfigureAwait(false);

    private async Task<GitHubAppConnectionSummary> ToSummaryAsync(
        GitHubAppConnection entity,
        CancellationToken cancellationToken)
    {
        var hasPrivateKey = await _secretStorage
            .CanDecryptSecretAsync(PrivateKeySecretKey(entity.Id), cancellationToken)
            .ConfigureAwait(false);
        var hasWebhookSecret = await _secretStorage
            .CanDecryptSecretAsync(WebhookSecretSecretKey(entity.Id), cancellationToken)
            .ConfigureAwait(false);
        var isComplete = entity.AppId > 0
            && !string.IsNullOrWhiteSpace(entity.Name)
            && hasPrivateKey
            && hasWebhookSecret;
        return new GitHubAppConnectionSummary(
            entity.Id,
            entity.Name,
            entity.AppId,
            entity.CreatedUtc,
            entity.UpdatedUtc,
            hasPrivateKey,
            hasWebhookSecret,
            isComplete);
    }

    private Task WriteSecretsAsync(Guid id, GitHubAppConnectionInput input, CancellationToken cancellationToken)
        => _secretStorage.SetSecretsAsync(new Dictionary<string, string>
        {
            [PrivateKeySecretKey(id)] = input.PrivateKey,
            [WebhookSecretSecretKey(id)] = input.WebhookSecret,
        }, cancellationToken);

    private async Task RestoreSecretsAsync(
        Guid id,
        string? privateKey,
        string? webhookSecret,
        CancellationToken cancellationToken)
    {
        if (privateKey is null || webhookSecret is null)
        {
            await _secretStorage.DeleteSecretsAsync(SecretKeys(id), cancellationToken).ConfigureAwait(false);
            if (privateKey is not null)
                await _secretStorage.SetSecretAsync(PrivateKeySecretKey(id), privateKey, cancellationToken).ConfigureAwait(false);
            if (webhookSecret is not null)
                await _secretStorage.SetSecretAsync(WebhookSecretSecretKey(id), webhookSecret, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _secretStorage.SetSecretsAsync(new Dictionary<string, string>
        {
            [PrivateKeySecretKey(id)] = privateKey,
            [WebhookSecretSecretKey(id)] = webhookSecret,
        }, cancellationToken).ConfigureAwait(false);
    }

    private static IEnumerable<string> SecretKeys(Guid id)
    {
        yield return PrivateKeySecretKey(id);
        yield return WebhookSecretSecretKey(id);
    }

    private static string PrivateKeySecretKey(Guid id) => $"github-app/{id:N}/private-key";

    private static string WebhookSecretSecretKey(Guid id) => $"github-app/{id:N}/webhook-secret";

    private static void ValidateInput(GitHubAppConnectionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > MaxNameLength)
        {
            throw new ArgumentException(
                $"Der Name muss zwischen 1 und {MaxNameLength} Zeichen lang sein.", nameof(input));
        }

        if (input.AppId <= 0)
            throw new ArgumentException("Die App-Id muss eine positive Zahl sein.", nameof(input));

        if (string.IsNullOrWhiteSpace(input.PrivateKey) || input.PrivateKey.Length > MaxPrivateKeyLength)
        {
            throw new ArgumentException(
                $"Der Private Key muss vorhanden sein und darf höchstens {MaxPrivateKeyLength} Zeichen umfassen.",
                nameof(input));
        }

        ValidatePrivateKey(input.PrivateKey);

        if (string.IsNullOrWhiteSpace(input.WebhookSecret) || input.WebhookSecret.Length > MaxWebhookSecretLength)
        {
            throw new ArgumentException(
                $"Das Webhook Secret muss vorhanden sein und darf höchstens {MaxWebhookSecretLength} Zeichen umfassen.",
                nameof(input));
        }
    }

    private static void ValidatePrivateKey(string privateKey)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(privateKey);
            var parameters = rsa.ExportParameters(includePrivateParameters: true);
            if (parameters.D is null || parameters.D.All(b => b == 0))
                throw new ArgumentException("Der Private Key enthält keinen privaten RSA-Schlüssel.");
        }
        catch (CryptographicException ex)
        {
            throw new ArgumentException("Der Private Key ist kein gültiger PEM-kodierter RSA-Private-Key.", ex);
        }
    }
}

/// <summary>Eingabedaten einer GitHub-App-Anbindung.</summary>
/// <param name="Name">Der Anzeigename.</param>
/// <param name="AppId">Die numerische GitHub-App-Id.</param>
/// <param name="PrivateKey">Der PEM-kodierte RSA-Private-Key.</param>
/// <param name="WebhookSecret">Das Webhook Secret.</param>
public sealed record GitHubAppConnectionInput(
    string Name,
    long AppId,
    string PrivateKey,
    string WebhookSecret);

/// <summary>Nicht geheime Sicht auf eine GitHub-App-Anbindung.</summary>
/// <param name="Id">Die serverseitige Anbindungs-Id.</param>
/// <param name="Name">Der Anzeigename.</param>
/// <param name="AppId">Die numerische GitHub-App-Id.</param>
/// <param name="CreatedUtc">Der Anlagezeitpunkt.</param>
/// <param name="UpdatedUtc">Der letzte Aktualisierungszeitpunkt.</param>
/// <param name="HasPrivateKey">Ob ein Private Key im SecretStorage vorliegt.</param>
/// <param name="HasWebhookSecret">Ob ein Webhook Secret im SecretStorage vorliegt.</param>
/// <param name="IsComplete">Ob alle erforderlichen Anbindungsdaten vollständig vorliegen.</param>
public sealed record GitHubAppConnectionSummary(
    Guid Id,
    string Name,
    long AppId,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    bool HasPrivateKey,
    bool HasWebhookSecret,
    bool IsComplete);

/// <summary>Aggregierter Vollständigkeitsstatus aller Anbindungen.</summary>
/// <param name="TotalCount">Anzahl aller Anbindungen.</param>
/// <param name="CompleteCount">Anzahl vollständiger Anbindungen.</param>
/// <param name="IncompleteCount">Anzahl unvollständiger Anbindungen.</param>
/// <param name="IsComplete">Ob mindestens eine Anbindung existiert und alle vollständig sind.</param>
/// <param name="Connections">Die nicht geheimen Anbindungsdaten samt Einzelstatus.</param>
public sealed record GitHubAppConnectionsStatus(
    int TotalCount,
    int CompleteCount,
    int IncompleteCount,
    bool IsComplete,
    IReadOnlyList<GitHubAppConnectionSummary> Connections);

/// <summary>Webhook-Ablehnungszustand einer Anbindung für die Fehlersicht.</summary>
/// <param name="Id">Die serverseitige Anbindungs-Id.</param>
/// <param name="Name">Der Anzeigename der Anbindung.</param>
/// <param name="RejectedCount">Die Anzahl wegen ungültiger Signatur/Secret abgelehnter Zustellungen.</param>
/// <param name="LastRejectedUtc">Der Zeitpunkt der letzten Ablehnung (UTC).</param>
public sealed record GitHubAppWebhookRejectionState(
    Guid Id,
    string Name,
    long RejectedCount,
    DateTimeOffset? LastRejectedUtc);

/// <summary>Serverinternes Authentifizierungsmaterial einer Anbindung.</summary>
/// <param name="AppId">Die numerische GitHub-App-Id.</param>
/// <param name="PrivateKey">Der PEM-kodierte RSA-Private-Key.</param>
public sealed record GitHubAppAuthenticationMaterial(long AppId, string PrivateKey);
