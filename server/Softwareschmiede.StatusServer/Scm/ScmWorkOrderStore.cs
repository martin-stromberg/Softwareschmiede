using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Scm;

/// <summary>SCM-neutrale Auftragsverwaltung des Transport-Puffers. Der Store kennt
/// keine Provider-Implementierung und kann von jedem SCM-Eingang verwendet werden,
/// der bereits eine generische <see cref="ScmEventObservation"/> erzeugt hat.</summary>
public sealed class ScmWorkOrderStore
{
    /// <summary>Maximale Anzahl fehlgeschlagener Verarbeitungsversuche vor dem dauerhaften Endstatus.</summary>
    public const int MaxAttempts = 8;

    /// <summary>Aufbewahrungsdauer von Aufträgen in einem Endstatus.</summary>
    public static readonly TimeSpan TerminalRetention = TimeSpan.FromDays(30);

    /// <summary>Maximale Länge der persistierten Fehlerdiagnose.</summary>
    public const int MaxErrorLength = 4000;

    /// <summary>JSON-Konventionen der generischen SCM-Ereignisserialisierung.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den SCM-neutralen Auftragsspeicher.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public ScmWorkOrderStore(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Bildet den installationsbezogenen fachlichen Deduplizierungsschlüssel.</summary>
    /// <param name="providerInstallationKey">Die opaque Installationsidentität.</param>
    /// <param name="eventKey">Der inhalts- und versionsbewusste Ereignisschlüssel.</param>
    /// <returns>Der eindeutige deduplizierende Auftragsschlüssel.</returns>
    public static string CreateDeduplicationKey(string providerInstallationKey, string eventKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerInstallationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventKey);
        return providerInstallationKey.Trim() + "/" + eventKey.Trim();
    }

    /// <summary>Berechnet die gestufte Retry-Verzögerung inklusive begrenztem Jitter.</summary>
    /// <param name="failedAttempts">Die Anzahl bisher fehlgeschlagener Versuche.</param>
    /// <returns>Die Verzögerung bis zum nächsten Versuch.</returns>
    public static TimeSpan RetryDelay(int failedAttempts)
    {
        var delay = failedAttempts switch
        {
            <= 1 => TimeSpan.FromSeconds(30),
            2 => TimeSpan.FromMinutes(2),
            3 => TimeSpan.FromMinutes(10),
            _ => TimeSpan.FromMinutes(30),
        };
        return delay + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 3000));
    }

    /// <summary>Erzeugt eine neue, noch nicht persistierte Pending-Auftragsentität.</summary>
    /// <param name="input">Die SCM-neutrale Auftragseingabe.</param>
    /// <returns>Die vollständig befüllte Auftragsentität.</returns>
    public ScmWorkOrder CreatePendingEntity(ScmWorkOrderInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Observation);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.ProviderInstallationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.EventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.ReferenceNodeId);

        var observation = input.Observation;
        var repository = observation.Reference.Repository;
        var now = _timeProvider.GetUtcNow();
        return new ScmWorkOrder
        {
            Id = Guid.NewGuid(),
            ScmType = repository.ProviderPrefix,
            ProviderInstallationKey = input.ProviderInstallationKey.Trim(),
            Host = repository.Host,
            RepositoryId = repository.RepositoryId,
            NumericRepositoryId = repository.NumericRepositoryId,
            RepositoryOwner = repository.Owner,
            RepositoryName = repository.Name,
            EventType = input.EventType.Trim(),
            ReferenceKind = observation.Reference.Kind.ToString(),
            ReferenceNumber = observation.Reference.Number,
            ReferenceNodeId = input.ReferenceNodeId.Trim(),
            ReferenceUrl = observation.Url,
            EventTimestampUtc = observation.CreatedAt,
            Status = ScmWorkOrderStatus.Pending,
            EventJson = JsonSerializer.Serialize(observation, JsonOptions),
            EventKey = observation.EventKey,
            DeduplicationKey = CreateDeduplicationKey(input.ProviderInstallationKey, observation.EventKey),
            SourceDeliveryKey = input.SourceDeliveryKey,
            AttemptCount = 0,
            CreatedUtc = now,
            UpdatedUtc = now,
        };
    }

    /// <summary>Prüft, ob bereits ein Auftrag mit demselben fachlichen Deduplizierungsschlüssel existiert.</summary>
    /// <param name="deduplicationKey">Der fachliche Auftragsschlüssel.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der Auftrag bereits existiert.</returns>
    public Task<bool> ExistsByDeduplicationKeyAsync(string deduplicationKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deduplicationKey);
        return _db.ScmWorkOrders.AsNoTracking().AnyAsync(o => o.DeduplicationKey == deduplicationKey, cancellationToken);
    }

    /// <summary>Reserviert einen fälligen Auftrag atomar oder erneuert/übernimmt eine eigene
    /// bzw. abgelaufene Reservierung. Das einzelne UPDATE ist die vorbereitete Grundlage
    /// für die spätere HTTP-Abholschnittstelle und vermeidet Read-modify-write-Rennen.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="owner">Der eindeutige Reservierungsbesitzer.</param>
    /// <param name="leaseDuration">Die Lease-Dauer.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Reservierung erworben wurde.</returns>
    public async Task<bool> TryReserveAsync(Guid id, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (leaseDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(leaseDuration), "Die Lease-Dauer muss positiv sein.");

        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var leaseUntilMs = now.Add(leaseDuration).ToUnixTimeMilliseconds();
        var ownerValue = owner.Trim();
        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = {"Running"},
                "LeaseOwner" = {ownerValue},
                "LeaseUntilUtc" = {leaseUntilMs},
                "UpdatedUtc" = {nowMs}
            WHERE "Id" = {id}
              AND (
                    ("Status" = {"Pending"} AND ("NextAttemptUtc" IS NULL OR "NextAttemptUtc" <= {nowMs}))
                 OR ("Status" = {"Running"} AND ("LeaseOwner" = {ownerValue} OR "LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {nowMs}))
              )
            """, cancellationToken).ConfigureAwait(false);
        return rows == 1;
    }

    /// <summary>Markiert einen owner-gebundenen laufenden Auftrag atomar als erfolgreich abgeschlossen.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="owner">Der Reservierungsbesitzer.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Endmeldung angenommen wurde.</returns>
    public async Task<bool> MarkCompletedAsync(Guid id, string owner, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var ownerValue = owner.Trim();
        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = {"Completed"},
                "LeaseOwner" = NULL,
                "LeaseUntilUtc" = NULL,
                "NextAttemptUtc" = NULL,
                "LastError" = NULL,
                "CompletedUtc" = {nowMs},
                "UpdatedUtc" = {nowMs}
            WHERE "Id" = {id}
              AND "Status" = {"Running"}
              AND "LeaseOwner" = {ownerValue}
            """, cancellationToken).ConfigureAwait(false);
        return rows == 1;
    }

    /// <summary>Registriert den Fehlschlag einer owner-gebundenen Verarbeitung und plant
    /// entweder den nächsten Versuch oder markiert den Auftrag nach MaxAttempts dauerhaft als fehlgeschlagen.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="owner">Der Reservierungsbesitzer.</param>
    /// <param name="diagnosis">Die providerneutrale Fehlerdiagnose.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Fehlermeldung angenommen wurde.</returns>
    public async Task<bool> RecordFailureAsync(Guid id, string owner, string diagnosis, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnosis);
        var ownerValue = owner.Trim();
        var order = await _db.ScmWorkOrders.FirstOrDefaultAsync(
                o => o.Id == id && o.Status == ScmWorkOrderStatus.Running && o.LeaseOwner == ownerValue,
                cancellationToken)
            .ConfigureAwait(false);
        if (order is null)
            return false;

        var now = _timeProvider.GetUtcNow();
        order.AttemptCount++;
        order.LastError = diagnosis.Length <= MaxErrorLength ? diagnosis : diagnosis[..MaxErrorLength];
        order.LeaseOwner = null;
        order.LeaseUntilUtc = null;
        order.UpdatedUtc = now;
        if (order.AttemptCount >= MaxAttempts)
        {
            order.Status = ScmWorkOrderStatus.Failed;
            order.NextAttemptUtc = null;
            order.FailedUtc = now;
        }
        else
        {
            order.Status = ScmWorkOrderStatus.Pending;
            order.NextAttemptUtc = now.Add(RetryDelay(order.AttemptCount));
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Entfernt Aufträge in einem Endstatus, deren Endzeitpunkt die Retention überschritten hat.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl entfernter Aufträge.</returns>
    public async Task<int> CleanupRetainedAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = _timeProvider.GetUtcNow().Subtract(TerminalRetention);
        var stale = await _db.ScmWorkOrders
            .Where(o =>
                (o.Status == ScmWorkOrderStatus.Completed && o.CompletedUtc != null && o.CompletedUtc <= cutoff)
                || (o.Status == ScmWorkOrderStatus.Failed && o.FailedUtc != null && o.FailedUtc <= cutoff))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (stale.Count == 0)
            return 0;
        _db.ScmWorkOrders.RemoveRange(stale);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return stale.Count;
    }
}
