using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;
using Softwareschmiede.StatusServer.Statistics;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Durable Entgegennahme bereits signaturvalidierter GitHub-Webhook-Zustellungen.</summary>
public interface IGitHubWebhookIngestionService
{
    /// <summary>Speichert eine validierte Zustellung atomar und dedupliziert sie über
    /// ihre GitHub-Delivery-Kennung.</summary>
    /// <param name="connectionId">Die serverseitige Anbindungs-Id.</param>
    /// <param name="deliveryId">Die Kennung aus <c>X-GitHub-Delivery</c>.</param>
    /// <param name="eventType">Der Ereignistyp aus <c>X-GitHub-Event</c>.</param>
    /// <param name="rawPayload">Der exakte rohe Request-Body.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Id und Empfangszeitpunkt des Belegs sowie die Information, ob er bereits vorlag.</returns>
    Task<GitHubWebhookIngestionResult> StoreAsync(
        Guid connectionId,
        string deliveryId,
        string eventType,
        byte[] rawPayload,
        CancellationToken cancellationToken = default);
}

/// <summary>Entity-Framework-Implementierung der durable Webhook-Entgegennahme.</summary>
public sealed class GitHubWebhookIngestionService : IGitHubWebhookIngestionService
{
    /// <summary>Maximale Länge der GitHub-Delivery-Kennung.</summary>
    public const int MaxDeliveryIdLength = 100;

    /// <summary>Maximale Länge des GitHub-Ereignistyps.</summary>
    public const int MaxEventTypeLength = 100;

    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;
    private readonly GitHubWebhookEventTransformer _transformer;
    private readonly ScmWorkOrderStore _workOrders;
    private readonly RepositoryCatalogService _repositoryCatalog;

    /// <summary>Erstellt den Entgegennahme-Service.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    /// <param name="transformer">Der GitHub-spezifische Ereignis-Transformer.</param>
    /// <param name="workOrders">Der SCM-neutrale Auftragsspeicher.</param>
    /// <param name="repositoryCatalog">Der Repository-Katalog für Beobachtungs-Upserts.</param>
    public GitHubWebhookIngestionService(
        StatusServerDbContext db,
        TimeProvider timeProvider,
        GitHubWebhookEventTransformer transformer,
        ScmWorkOrderStore workOrders,
        RepositoryCatalogService repositoryCatalog)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(transformer);
        ArgumentNullException.ThrowIfNull(workOrders);
        ArgumentNullException.ThrowIfNull(repositoryCatalog);
        _db = db;
        _timeProvider = timeProvider;
        _transformer = transformer;
        _workOrders = workOrders;
        _repositoryCatalog = repositoryCatalog;
    }

    /// <inheritdoc/>
    public async Task<GitHubWebhookIngestionResult> StoreAsync(
        Guid connectionId,
        string deliveryId,
        string eventType,
        byte[] rawPayload,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deliveryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentNullException.ThrowIfNull(rawPayload);

        var normalizedDeliveryId = NormalizeDeliveryId(deliveryId);
        var normalizedEventType = eventType.Trim();
        if (normalizedDeliveryId.Length > MaxDeliveryIdLength)
            throw new ArgumentException($"Die Delivery-Kennung darf höchstens {MaxDeliveryIdLength} Zeichen umfassen.", nameof(deliveryId));
        if (normalizedEventType.Length > MaxEventTypeLength)
            throw new ArgumentException($"Der Ereignistyp darf höchstens {MaxEventTypeLength} Zeichen umfassen.", nameof(eventType));

        var existing = await _db.GitHubWebhookDeliveries
            .AsNoTracking()
            .Where(d => d.DeliveryId == normalizedDeliveryId)
            .Select(d => new { d.Id, d.ReceivedUtc })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
            return new GitHubWebhookIngestionResult(existing.Id, existing.ReceivedUtc, IsDuplicate: true);

        // Die Transformation erfolgt vor der durable Annahme. Unterstützte, aber
        // unvollständige/nicht zugeordnete Payloads lösen hier eine Ausnahme aus,
        // sodass der Endpunkt 5xx liefert und GitHub die Zustellung wiederholen kann.
        var transformation = await _transformer.TransformAsync(
                connectionId, normalizedEventType, rawPayload, normalizedDeliveryId, cancellationToken)
            .ConfigureAwait(false);
        var workOrders = new List<ScmWorkOrder>();
        if (transformation.WorkOrder is not null)
        {
            foreach (var consumerKind in await _workOrders.ListEnabledConsumerKindsAsync(cancellationToken).ConfigureAwait(false))
            {
                workOrders.Add(_workOrders.CreatePendingEntity(transformation.WorkOrder with { ConsumerKind = consumerKind }));
            }
        }

        var receivedUtc = _timeProvider.GetUtcNow();
        var storedPayload = GitHubWebhookPayloadLimits.TruncateForStorage(rawPayload);
        var entity = new GitHubWebhookDelivery
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            DeliveryId = normalizedDeliveryId,
            EventType = normalizedEventType,
            RawPayload = storedPayload,
            PayloadSha256 = GitHubWebhookPayloadLimits.CreateOriginalSha256(rawPayload),
            RawPayloadTruncated = storedPayload.Length != rawPayload.Length,
            ReceivedUtc = receivedUtc,
        };

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        _db.GitHubWebhookDeliveries.Add(entity);
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (IsDuplicateDeliveryException(ex))
        {
            // Zwei gleichzeitige Zustellungen können beide die Vorprüfung passieren.
            // Der eindeutige Index ist die authoritative Idempotenz-Grenze; der Verlierer
            // quittiert dieselbe Lieferung als Duplikat, statt eine zweite Wirkung zu erzeugen.
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            _db.Entry(entity).State = EntityState.Detached;
            foreach (var workOrder in workOrders)
                _db.Entry(workOrder).State = EntityState.Detached;
            var winner = await _db.GitHubWebhookDeliveries
                .AsNoTracking()
                .Where(d => d.DeliveryId == normalizedDeliveryId)
                .Select(d => new { d.Id, d.ReceivedUtc })
                .FirstAsync(cancellationToken)
                .ConfigureAwait(false);
            return new GitHubWebhookIngestionResult(winner.Id, winner.ReceivedUtc, IsDuplicate: true);
        }

        foreach (var workOrder in workOrders)
        {
            if (await _workOrders.ExistsByDeduplicationKeyAsync(workOrder.DeduplicationKey, cancellationToken).ConfigureAwait(false))
                continue;

            await _workOrders.AssignServerSequenceAsync(workOrder, cancellationToken).ConfigureAwait(false);
            _db.ScmWorkOrders.Add(workOrder);
            try
            {
                await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (IsDuplicateWorkOrderException(ex))
            {
                // Der eindeutige fachliche Auftragsschlüssel ist die authoritative
                // Push/Pull-Dedup-Grenze. Der neue Rohbeleg bleibt durable, aber die
                // bereits vorhandene Auftragsversion bleibt die einzige Verarbeitungseinheit.
                _db.Entry(workOrder).State = EntityState.Detached;
            }
        }

        // Nach erfolgreicher Signaturverarbeitung werden repository.id/full_name aus der
        // validierten Payload in derselben Transaktion in den Repository-Katalog übernommen.
        // Die Beobachtung löst selbst keine Issue-Synchronisation aus; Payloads werden nicht geloggt.
        await _repositoryCatalog.IngestWebhookRepositoryAsync(rawPayload, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GitHubWebhookIngestionResult(entity.Id, receivedUtc, IsDuplicate: false);
    }

    private static string NormalizeDeliveryId(string deliveryId)
        => deliveryId.Trim().ToLowerInvariant();

    private static bool IsDuplicateDeliveryException(DbUpdateException exception)
        => exception.InnerException is SqliteException sqliteException
            && sqliteException.SqliteErrorCode == 19
            && sqliteException.Message.Contains("GitHubWebhookDeliveries.DeliveryId", StringComparison.OrdinalIgnoreCase);

    private static bool IsDuplicateWorkOrderException(DbUpdateException exception)
        => exception.InnerException is SqliteException sqliteException
            && sqliteException.SqliteErrorCode == 19
            && (sqliteException.Message.Contains("ScmWorkOrders.DeduplicationKey", StringComparison.OrdinalIgnoreCase)
                || sqliteException.Message.Contains("ScmWorkOrders.EventVersionKey", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Ergebnis der durable Webhook-Entgegennahme.</summary>
/// <param name="DeliveryRowId">Die serverseitige Id des gespeicherten Zustellbelegs.</param>
/// <param name="ReceivedUtc">Der UTC-Empfangszeitpunkt der ersten Entgegennahme.</param>
/// <param name="IsDuplicate">Ob die Delivery-Kennung bereits dauerhaft vorlag.</param>
public sealed record GitHubWebhookIngestionResult(
    Guid DeliveryRowId,
    DateTimeOffset ReceivedUtc,
    bool IsDuplicate);
