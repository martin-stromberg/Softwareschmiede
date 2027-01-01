using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.StatusContracts;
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
    /// <param name="consumerKind">Die Consumer-Art des deduplizierten Transportauftrags.</param>
    /// <returns>Der eindeutige deduplizierende Auftragsschlüssel.</returns>
    public static string CreateDeduplicationKey(
        string providerInstallationKey,
        string eventKey,
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerInstallationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventKey);
        var legacyKey = providerInstallationKey.Trim() + "/" + eventKey.Trim();
        return consumerKind == ScmWorkOrderConsumerKind.Classic
            ? legacyKey
            : "consumer/" + consumerKind.ToString() + "/" + legacyKey;
    }

    /// <summary>Bildet den stabilen Schlüssel des logischen serverseitigen Ereignisstroms.</summary>
    /// <param name="consumerKind">Die Consumer-Art des Transportstroms.</param>
    /// <param name="providerInstallationKey">Die opaque Installationsidentität.</param>
    /// <param name="observation">Die generische Beobachtung.</param>
    /// <returns>Der Schlüssel des logischen Transport-Ereignisstroms.</returns>
    public static string CreateEventStreamKey(
        ScmWorkOrderConsumerKind consumerKind,
        string providerInstallationKey,
        ScmEventObservation observation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerInstallationKey);
        ArgumentNullException.ThrowIfNull(observation);
        var repository = observation.Reference.Repository;
        return string.Join('/', new[]
        {
            consumerKind.ToString(),
            providerInstallationKey.Trim(),
            repository.Host.ToLowerInvariant(),
            repository.RepositoryId,
        }.Select(Uri.EscapeDataString));
    }

    /// <summary>Bildet den installationsbezogenen Versionsschlüssel ohne Body-Hash.
    /// Er entspricht dem führenden identitäts- und revisionstragenden Teil des EventKeys
    /// und ist die Reconciliation-Grenze für Erstellungsereignisse, deren Text zwischen
    /// Webhook und API-Abgleich nachträglich bearbeitet worden sein kann.</summary>
    /// <param name="providerInstallationKey">Die opaque Installationsidentität.</param>
    /// <param name="observation">Die generische Beobachtung.</param>
    /// <param name="consumerKind">Die Consumer-Art des deduplizierten Transportauftrags.</param>
    /// <returns>Der eindeutige versionierte Auftragsidentitätsschlüssel ohne Inhaltshash.</returns>
    public static string CreateEventVersionKey(
        string providerInstallationKey,
        ScmEventObservation observation,
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerInstallationKey);
        ArgumentNullException.ThrowIfNull(observation);
        var versionedIdentity = observation.ContentKind == ScmContentKind.State && observation.NormalizedEvent is not null
            ? observation.EventKey
            : observation.ContentKey
                + "/" + observation.Revision.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        var legacyKey = providerInstallationKey.Trim() + "/" + versionedIdentity;
        return consumerKind == ScmWorkOrderConsumerKind.Classic
            ? legacyKey
            : "consumer/" + consumerKind.ToString() + "/" + legacyKey;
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
            ConsumerKind = input.ConsumerKind,
            EventStreamKey = CreateEventStreamKey(input.ConsumerKind, input.ProviderInstallationKey, observation),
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
            EventVersionKey = CreateEventVersionKey(input.ProviderInstallationKey, observation, input.ConsumerKind),
            DeduplicationKey = CreateDeduplicationKey(input.ProviderInstallationKey, observation.EventKey, input.ConsumerKind),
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

    /// <summary>Vergibt atomar die nächste persistente Transportsequenz des Auftragsstroms.
    /// Die Vergabe nutzt einen einzelnen SQLite-Upsert und beteiligt sich an einer bereits
    /// geöffneten EF-Transaktion des Kontexts, sodass sie mit der durable Auftragsanlage
    /// gemeinsam committed oder vollständig zurückgerollt wird.</summary>
    /// <param name="workOrder">Der noch nicht persistierte Auftrag.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task AssignServerSequenceAsync(ScmWorkOrder workOrder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workOrder);
        ArgumentException.ThrowIfNullOrWhiteSpace(workOrder.EventStreamKey);
        var sequences = await _db.Database.SqlQuery<long>($"""
            INSERT INTO "ScmWorkOrderEventStreams" ("StreamKey", "LastSequence")
            VALUES ({workOrder.EventStreamKey}, 1)
            ON CONFLICT("StreamKey") DO UPDATE
            SET "LastSequence" = "LastSequence" + 1
            RETURNING "LastSequence"
            """).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (sequences.Count != 1 || sequences[0] <= 0)
            throw new InvalidOperationException($"Die serverseitige Sequenz des Ereignisstroms '{workOrder.EventStreamKey}' konnte nicht vergeben werden.");
        workOrder.ServerSequence = sequences[0];
    }

    /// <summary>Listet die aktiven Consumer-Arten anhand nicht widerrufener Relay-Tokens.
    /// Ohne aktives Token bleibt aus Kompatibilitätsgründen ausschließlich der klassische
    /// Strom aktiv; smarte Aufträge entstehen erst nach expliziter Registrierung eines
    /// smarten Tokens.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die aktiven Consumer-Arten.</returns>
    public async Task<IReadOnlyList<ScmWorkOrderConsumerKind>> ListEnabledConsumerKindsAsync(
        CancellationToken cancellationToken = default)
    {
        var kinds = await _db.RelayTokens.AsNoTracking()
            .Where(t => t.RevokedUtc == null)
            .Select(t => t.ConsumerKind)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (kinds.Count == 0)
            return [ScmWorkOrderConsumerKind.Classic];
        return kinds.OrderBy(k => k).ToArray();
    }

    /// <summary>Fügt eine SCM-neutrale Auftragseingabe als Pending-Auftrag idempotent hinzu.
    /// Die eindeutigen fachlichen Deduplizierungs- und Erstellungsereignis-Versionsschlüssel sind die authoritative Grenze;
    /// ein gleichzeitig oder bereits eingestellter Auftrag bleibt die einzige
    /// Verarbeitungseinheit und erzeugt keinen Fehler.</summary>
    /// <param name="input">Die SCM-neutrale Auftragseingabe.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn ein neuer Auftrag persistiert wurde;
    /// andernfalls <see langword="false"/> für einen fachlich vorhandenen Auftrag.</returns>
    public async Task<bool> TryAddPendingIfAbsentAsync(
        ScmWorkOrderInput input,
        CancellationToken cancellationToken = default)
    {
        var workOrder = CreatePendingEntity(input);
        if (await ExistsByDeduplicationKeyAsync(workOrder.DeduplicationKey, cancellationToken).ConfigureAwait(false)
            || await _db.ScmWorkOrders.AsNoTracking().AnyAsync(
                o => o.EventVersionKey == workOrder.EventVersionKey,
                cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await AssignServerSequenceAsync(workOrder, cancellationToken).ConfigureAwait(false);
        _db.ScmWorkOrders.Add(workOrder);
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException ex) when (IsDuplicateWorkOrderException(ex))
        {
            // Check-then-create kann bei zwei gleichzeitigen Reconciliation-/Webhook-Läufen
            // verlieren. Der Unique-Index entscheidet; der Verlierer ist erfolgreich idempotent.
            // Die Transaktion wird beim Verlassen zurückgerollt, sodass auch keine Sequenz
            // für einen nicht persistierten Auftrag durable verbraucht wird.
            _db.Entry(workOrder).State = EntityState.Detached;
            return false;
        }
    }

    private static bool IsDuplicateWorkOrderException(DbUpdateException exception)
        => exception.InnerException is SqliteException sqliteException
            && sqliteException.SqliteErrorCode == 19
            && (sqliteException.Message.Contains("ScmWorkOrders.DeduplicationKey", StringComparison.OrdinalIgnoreCase)
                || sqliteException.Message.Contains("ScmWorkOrders.EventVersionKey", StringComparison.OrdinalIgnoreCase));

    /// <summary>Lädt einen einzelnen Auftrag ohne Änderungsverfolgung.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der Auftrag oder <see langword="null"/>, wenn er nicht existiert.</returns>
    public Task<ScmWorkOrder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => _db.ScmWorkOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    /// <summary>Listet die aktuell fälligen, nicht aktiv reservierten Aufträge des ursprünglichen
    /// Ereignisvertrags in Erstellungsreihenfolge.</summary>
    /// <param name="maxCount">Die maximale Anzahl zurückgegebener Aufträge.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die abholbaren Aufträge ohne Änderungsverfolgung.</returns>
    public Task<IReadOnlyList<ScmWorkOrder>> ListAvailableAsync(
        int maxCount,
        CancellationToken cancellationToken)
        => ListAvailableAsync(maxCount, ScmWorkOrderConsumerKind.Classic, cancellationToken);

    /// <summary>Listet die aktuell fälligen Aufträge einer Consumer-Art.</summary>
    /// <param name="maxCount">Die maximale Anzahl zurückgegebener Aufträge.</param>
    /// <param name="consumerKind">Die serverseitig authoritative Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die abholbaren Aufträge ohne Änderungsverfolgung.</returns>
    public Task<IReadOnlyList<ScmWorkOrder>> ListAvailableAsync(
        int maxCount,
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic,
        CancellationToken cancellationToken = default)
        => ListAvailableCoreAsync(maxCount, restrictToLegacyEventContract: false, consumerKind, cancellationToken);

    /// <summary>Listet die aktuell fälligen, nicht aktiv reservierten Aufträge in Erstellungsreihenfolge.
    /// Die Abfrage nutzt den vorhandenen Status/Fälligkeitsindex und bleibt bei Leerabrufen eine
    /// einzelne begrenzte Indexabfrage ohne weitere Ressourcen.</summary>
    /// <param name="maxCount">Die maximale Anzahl zurückgegebener Aufträge.</param>
    /// <param name="includeExtendedEventContract">Ob der Aufrufer den erweiterten Ereignisdatenvertrag 2 deklariert.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die abholbaren Aufträge ohne Änderungsverfolgung.</returns>
    public Task<IReadOnlyList<ScmWorkOrder>> ListAvailableForEventContractAsync(
        int maxCount,
        bool includeExtendedEventContract,
        CancellationToken cancellationToken)
        => ListAvailableForEventContractAsync(
            maxCount,
            includeExtendedEventContract,
            ScmWorkOrderConsumerKind.Classic,
            cancellationToken);

    /// <summary>Listet die aktuell fälligen Aufträge einer Consumer-Art passend zum deklarierten Ereignisvertrag.</summary>
    /// <param name="maxCount">Die maximale Anzahl zurückgegebener Aufträge.</param>
    /// <param name="includeExtendedEventContract">Ob der Aufrufer den erweiterten Ereignisdatenvertrag 2 deklariert.</param>
    /// <param name="consumerKind">Die serverseitig authoritative Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die abholbaren Aufträge ohne Änderungsverfolgung.</returns>
    public Task<IReadOnlyList<ScmWorkOrder>> ListAvailableForEventContractAsync(
        int maxCount,
        bool includeExtendedEventContract,
        ScmWorkOrderConsumerKind consumerKind = ScmWorkOrderConsumerKind.Classic,
        CancellationToken cancellationToken = default)
        => ListAvailableCoreAsync(maxCount, restrictToLegacyEventContract: !includeExtendedEventContract, consumerKind, cancellationToken);

    private async Task<IReadOnlyList<ScmWorkOrder>> ListAvailableCoreAsync(
        int maxCount,
        bool restrictToLegacyEventContract,
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken)
    {
        if (maxCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCount), "Die maximale Anzahl muss positiv sein.");

        var now = _timeProvider.GetUtcNow();
        var query = _db.ScmWorkOrders.AsNoTracking()
            .Where(o => o.ConsumerKind == consumerKind)
            .Where(o =>
                (o.Status == ScmWorkOrderStatus.Pending && (o.NextAttemptUtc == null || o.NextAttemptUtc <= now))
                || (o.Status == ScmWorkOrderStatus.Running && (o.LeaseUntilUtc == null || o.LeaseUntilUtc <= now)));
        if (restrictToLegacyEventContract)
        {
            // Clients ohne deklarierte Vertragsfähigkeit 2 erhalten ausschließlich die drei
            // ursprünglichen Kombinationen. Dadurch können unbekannte neue Ereignisarten in
            // einem Mischstand niemals versehentlich als klassische Textbeobachtungen fehlgedeutet
            // werden; sie bleiben für neuere Clients bzw. die spätere Aufbereitung erhalten.
            query = query.Where(o =>
                o.EventType == "issues.opened"
                || o.EventType == "issue_comment.created"
                || o.EventType == "pull_request.opened");
        }

        return await query
            .OrderBy(o => o.ServerSequence)
            .ThenBy(o => o.CreatedUtc)
            .Take(maxCount)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Diagnose des terminalen Endes nach wiederholt verlorenen Zustellungen
    /// (Lease-Ablauf ohne jede Endmeldung der verarbeitenden Instanz).</summary>
    private const string LostDeliveryDiagnosis =
        "Die Zustellung wurde wiederholt ohne Endmeldung verloren (z. B. durch Absturz oder Neustart der verarbeitenden Installation); die maximale Zustellversuchszahl ist erreicht. " +
        "Prüfen Sie die Stabilität und Erreichbarkeit der verarbeitenden Installation und geben Sie den Auftrag anschließend erneut frei.";

    /// <summary>Reserviert einen fälligen Auftrag atomar oder erneuert/übernimmt eine eigene
    /// bzw. abgelaufene Reservierung. Zähl- und Fairnessregeln der verteilten Endlichkeit:
    /// Eine Lease-Übernahme nach Ablauf zählt als Zustellversuch, weil die vorherige Zustellung
    /// ohne Endmeldung verloren ging; eine gültige Verlängerung durch denselben Besitzer zählt
    /// nicht. Erreicht die Zählung dabei das Maximum, wird der Auftrag statt einer erneuten
    /// Zustellung terminal — ein Crash-Muster kann die Zustellung so nicht unbegrenzt fortsetzen.
    /// Zusätzlich ist jeder Besitzer, der den Auftrag als nicht zuständig freigegeben hat,
    /// bis zu seiner individuell persistierten Sperrfrist (<c>ScmWorkOrderReleaseBackoffs</c>)
    /// von der erneuten Reservierung ausgeschlossen; für alle anderen Instanzen bleibt der
    /// Auftrag davon unberührt sofort abholbar. Weil die Menge aller freigebenden Besitzer
    /// auftragsbezogen persistent ist, können mehrere falsche Instanzen im Round-Robin ihre
    /// Sperrfristen nicht gegenseitig löschen.</summary>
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
        var pendingStatus = ScmWorkOrderStatus.Pending.ToString();
        var runningStatus = ScmWorkOrderStatus.Running.ToString();
        var failedStatus = ScmWorkOrderStatus.Failed.ToString();
        var maxAttempts = MaxAttempts;

        // Vorsorge-Terminalisierung: Eine abgelaufene Lease bedeutet, dass die vorherige
        // Zustellung ohne Endmeldung verloren ging. Diese verlorene Zustellung wird genau einmal
        // gezählt — hier beim ersten Übernahmeversuch irgendeiner Instanz. Würde die Zählung
        // dadurch das Zustellversuchs-Budget erreichen, wird der Auftrag nicht erneut zugestellt,
        // sondern terminal: Die nächste (neunte) Zustellung darf nicht stattfinden, weil das
        // Budget wie im Failure-Pfad acht Zustellungen umfasst. Das eigene UPDATE ist atomar
        // bedingt; verliert es, ist die Lease bereits anderweitig fortgeschrieben und die
        // normale Reservierung unten entscheidet.
        await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = {failedStatus},
                "LeaseOwner" = NULL,
                "LeaseUntilUtc" = NULL,
                "NextAttemptUtc" = NULL,
                "LastError" = {LostDeliveryDiagnosis},
                "FailedUtc" = {nowMs},
                "UpdatedUtc" = {nowMs},
                "AttemptCount" = "AttemptCount" + 1
            WHERE "Id" = {id}
              AND "Status" = {runningStatus}
              AND ("LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {nowMs})
              AND "AttemptCount" + 1 >= {maxAttempts}
            """, cancellationToken).ConfigureAwait(false);

        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = {runningStatus},
                "LeaseOwner" = {ownerValue},
                "LeaseUntilUtc" = {leaseUntilMs},
                "UpdatedUtc" = {nowMs},
                "AttemptCount" = CASE
                    WHEN "Status" = {runningStatus} AND "LeaseOwner" = {ownerValue} AND "LeaseUntilUtc" IS NOT NULL AND "LeaseUntilUtc" > {nowMs} THEN "AttemptCount"
                    WHEN "Status" = {pendingStatus} THEN "AttemptCount"
                    ELSE "AttemptCount" + 1
                END
            WHERE "Id" = {id}
              AND (
                    ("Status" = {pendingStatus} AND ("NextAttemptUtc" IS NULL OR "NextAttemptUtc" <= {nowMs}))
                 OR ("Status" = {runningStatus} AND ("LeaseOwner" = {ownerValue} OR "LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {nowMs}))
              )
              AND NOT EXISTS (
                    SELECT 1 FROM "ScmWorkOrderReleaseBackoffs" rb
                    WHERE rb."WorkOrderId" = "ScmWorkOrders"."Id"
                      AND rb."Owner" = {ownerValue}
                      AND rb."BackoffUntilUtc" > {nowMs})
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
        var runningStatus = ScmWorkOrderStatus.Running.ToString();
        var completedStatus = ScmWorkOrderStatus.Completed.ToString();
        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = {completedStatus},
                "LeaseOwner" = NULL,
                "LeaseUntilUtc" = NULL,
                "NextAttemptUtc" = NULL,
                "LastError" = NULL,
                "CompletedUtc" = {nowMs},
                "UpdatedUtc" = {nowMs}
            WHERE "Id" = {id}
              AND "Status" = {runningStatus}
              AND "LeaseOwner" = {ownerValue}
            """, cancellationToken).ConfigureAwait(false);
        return rows == 1;
    }

    /// <summary>Gibt eine owner-gebundene laufende Reservierung atomar wieder für die allgemeine Abholung frei.
    /// Ein Release ist die Nichtzuständigkeitsmeldung der Instanz; er wird als Zustellversuch gezählt und
    /// führt nach MaxAttempts zu einem sichtbaren terminalen Failed-Zustand statt zu einem unendlichen
    /// Release-Loop. Damit nicht zuständige Instanzen die Versuche nicht in Minuten verbrauchen können,
    /// wird der freigebende Besitzer über eine individuell persistierte, pro Besitzer eskalierende
    /// Sperrfrist (<c>ScmWorkOrderReleaseBackoffs</c>, dieselbe Staffel wie <see cref="RetryDelay"/> über
    /// den eigenen Freigabezähler des Besitzers) von der erneuten Reservierung ausgeschlossen.
    /// Die Sperrfristen aller freigebenden Besitzer bestehen nebeneinander: Eine Freigabe durch eine
    /// andere Instanz löscht die Frist des vorherigen Freigebers nicht — ein Round-Robin falscher
    /// Instanzen bedämpft damit jede falsche Instanz zunehmend selbst, während die zuständige Instanz
    /// (die niemals freigibt und daher nie in der Menge erscheint) jederzeit ungedämpft zugreifen kann.
    /// Der Auftrag selbst bleibt für jede andere Instanz sofort fällig (<c>NextAttemptUtc = NULL</c>):
    /// Der Server kennt keine Instanzregistrierung und kann fremde Zustellungen nicht beschleunigen —
    /// er muss sie aber auch nicht verzögern, weil die Dämpfung ausschließlich die freigebenden
    /// Besitzer trifft. Die Diagnose wird nur beim terminalen Übergang geschrieben, damit sie keine
    /// konkretere frühere Verarbeitungsfehler-Ursache überlagert.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="owner">Der Reservierungsbesitzer.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die eigene Reservierung freigegeben wurde.</returns>
    public async Task<bool> ReleaseAsync(Guid id, string owner, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var ownerValue = owner.Trim();
        var pendingStatus = ScmWorkOrderStatus.Pending.ToString();
        var runningStatus = ScmWorkOrderStatus.Running.ToString();
        var failedStatus = ScmWorkOrderStatus.Failed.ToString();
        var maxAttempts = MaxAttempts;
        // Die Sperrfrist für denselben Verbraucher folgt der bestehenden Retry-Staffel; wie in
        // RecordFailureAsync werden die Kandidaten vorab bestimmt und als Parameter ins atomare
        // Statement gegeben, damit die Staffel nicht an zwei Stellen abweicht. Im Upsert bezeichnet
        // die unqualifizierte Spalte "ReleaseCount" die bestehende Zeile, sodass die Eskalationsstufe
        // aus dem neuen (inkrementierten) eigenen Freigabezähler des Besitzers bestimmt wird.
        var backoff1Ms = now.Add(RetryDelay(1)).ToUnixTimeMilliseconds();
        var backoff2Ms = now.Add(RetryDelay(2)).ToUnixTimeMilliseconds();
        var backoff3Ms = now.Add(RetryDelay(3)).ToUnixTimeMilliseconds();
        var backoff4Ms = now.Add(RetryDelay(4)).ToUnixTimeMilliseconds();
        const string diagnosis =
            "Keine Instanz hat sich für diesen Auftrag zuständig erklärt; reservierende Instanzen haben ihn wieder freigegeben. " +
            "Typische Ursachen: Das Repository ist auf keiner empfangenden Installation einem aktiven Projekt zugeordnet, " +
            "oder die zuständige Installation verarbeitet diesen Ereignisstrom nicht (deaktivierte Überwachung bzw. smarte Orchestrierung) " +
            "oder ist vorübergehend nicht erreichbar. Beheben Sie die Zuordnung bzw. Aktivierung und geben Sie den Auftrag anschließend erneut frei.";

        // Auftragsumschaltung und Besitzer-Sperrfrist stehen in einer gemeinsamen Transaktion:
        // Die Freigabe ist nur dann vollständig, wenn auch das Eskalationsgedächtnis durable ist.
        // Ein zeitgleiches Rennen zweier Freigaben desselben Auftrags ist strukturell ausgeschlossen,
        // weil jeweils nur der aktuelle Lease-Besitzer freigeben kann.
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = CASE WHEN "AttemptCount" + 1 >= {maxAttempts} THEN {failedStatus} ELSE {pendingStatus} END,
                "AttemptCount" = "AttemptCount" + 1,
                "LastError" = CASE WHEN "AttemptCount" + 1 >= {maxAttempts} THEN {diagnosis} ELSE "LastError" END,
                "FailedUtc" = CASE WHEN "AttemptCount" + 1 >= {maxAttempts} THEN {nowMs} ELSE NULL END,
                "LeaseOwner" = NULL,
                "LeaseUntilUtc" = NULL,
                "NextAttemptUtc" = NULL,
                "UpdatedUtc" = {nowMs}
            WHERE "Id" = {id}
              AND "Status" = {runningStatus}
              AND "LeaseOwner" = {ownerValue}
            """, cancellationToken).ConfigureAwait(false);
        if (rows != 1)
            return false;

        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ScmWorkOrderReleaseBackoffs" ("WorkOrderId", "Owner", "ReleaseCount", "BackoffUntilUtc")
            VALUES ({id}, {ownerValue}, 1, {backoff1Ms})
            ON CONFLICT("WorkOrderId", "Owner") DO UPDATE SET
                "ReleaseCount" = "ReleaseCount" + 1,
                "BackoffUntilUtc" = CASE
                    WHEN "ReleaseCount" + 1 = 2 THEN {backoff2Ms}
                    WHEN "ReleaseCount" + 1 = 3 THEN {backoff3Ms}
                    ELSE {backoff4Ms}
                END
            """, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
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

        // Die komplette Zustandsumschaltung erfolgt bewusst in einem einzigen UPDATE:
        // Nur so bleibt die Endmeldung auch dann atomar owner-gebunden, wenn zeitgleich
        // eine Completion eingeht oder eine abgelaufene Lease von einer anderen Instanz
        // übernommen wird. Die möglichen nächsten Fälligkeiten werden vorab über dieselbe
        // RetryDelay-Staffel bestimmt und als Parameter in das atomare Statement gegeben,
        // damit die Staffel nicht an zwei Stellen gepflegt werden muss.
        var ownerValue = owner.Trim();
        var trimmedDiagnosis = diagnosis.Length <= MaxErrorLength ? diagnosis : diagnosis[..MaxErrorLength];
        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var retry1Ms = now.Add(RetryDelay(1)).ToUnixTimeMilliseconds();
        var retry2Ms = now.Add(RetryDelay(2)).ToUnixTimeMilliseconds();
        var retry3Ms = now.Add(RetryDelay(3)).ToUnixTimeMilliseconds();
        var retry4Ms = now.Add(RetryDelay(4)).ToUnixTimeMilliseconds();
        var maxAttempts = MaxAttempts;
        var pendingStatus = ScmWorkOrderStatus.Pending.ToString();
        var runningStatus = ScmWorkOrderStatus.Running.ToString();
        var failedStatus = ScmWorkOrderStatus.Failed.ToString();
        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "AttemptCount" = "AttemptCount" + 1,
                "LastError" = {trimmedDiagnosis},
                "LeaseOwner" = NULL,
                "LeaseUntilUtc" = NULL,
                "UpdatedUtc" = {nowMs},
                "Status" = CASE
                    WHEN "AttemptCount" + 1 >= {maxAttempts} THEN {failedStatus}
                    ELSE {pendingStatus}
                END,
                "NextAttemptUtc" = CASE
                    WHEN "AttemptCount" + 1 >= {maxAttempts} THEN NULL
                    WHEN "AttemptCount" + 1 <= 1 THEN {retry1Ms}
                    WHEN "AttemptCount" + 1 = 2 THEN {retry2Ms}
                    WHEN "AttemptCount" + 1 = 3 THEN {retry3Ms}
                    ELSE {retry4Ms}
                END,
                "FailedUtc" = CASE
                    WHEN "AttemptCount" + 1 >= {maxAttempts} THEN {nowMs}
                    ELSE "FailedUtc"
                END
            WHERE "Id" = {id}
              AND "Status" = {runningStatus}
              AND "LeaseOwner" = {ownerValue}
            """, cancellationToken).ConfigureAwait(false);
        return rows == 1;
    }

    /// <summary>Entfernt erfolgreich abgeschlossene Aufträge, deren Endzeitpunkt die
    /// Retention überschritten hat. Endgültig fehlgeschlagene Aufträge
    /// (<see cref="ScmWorkOrderStatus.Failed"/> nach <see cref="MaxAttempts"/> Versuchen)
    /// werden bewusst niemals automatisch entfernt: Sie sind ein dauerhafter
    /// Fehlerzustand, der für den Administrator sichtbar bleiben muss (Projektregel
    /// „kein lautloser Verlust") — die spurenbare Löschung nach 30 Tagen liefe der
    /// Fehlersichtbarkeit in der Server-Administration zuwider.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl entfernter Aufträge.</returns>
    public async Task<int> CleanupRetainedAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = _timeProvider.GetUtcNow().Subtract(TerminalRetention);
        var stale = await _db.ScmWorkOrders
            .Where(o => o.Status == ScmWorkOrderStatus.Completed && o.CompletedUtc != null && o.CompletedUtc <= cutoff)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (stale.Count == 0)
            return 0;
        _db.ScmWorkOrders.RemoveRange(stale);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return stale.Count;
    }

    /// <summary>Gibt einen endgültig fehlgeschlagenen Auftrag atomar für eine erneute
    /// Verarbeitung frei (Administrator-Handlung nach Ursachenbehebung): Status zurück
    /// auf <see cref="ScmWorkOrderStatus.Pending"/>, Versuchszähler zurückgesetzt,
    /// sofort fällig. Nur Aufträge im Endstatus <see cref="ScmWorkOrderStatus.Failed"/>
    /// werden verändert — die Bedingung steht im selben UPDATE, damit keine
    /// Rennbedingung mit einer gleichzeitigen Endmeldung entsteht.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der Auftrag endgültig fehlgeschlagen war
    /// und nun wieder ansteht.</returns>
    public async Task<bool> RequeueFailedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var pendingStatus = ScmWorkOrderStatus.Pending.ToString();
        var failedStatus = ScmWorkOrderStatus.Failed.ToString();
        // Neben dem Zählerreset gehört zum Neustart auch das Löschen der akkumulierten
        // Besitzer-Sperrfristen: Der administrative Requeue ist die bewusste Rücksetzung
        // nach Ursachenbehebung — zuvor freigebende (inzwischen korrigierte oder zuständig
        // gewordene) Instanzen dürfen danach nicht weiter gedämpft sein.
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await _db.Database.ExecuteSqlAsync($"""
            UPDATE "ScmWorkOrders"
            SET "Status" = {pendingStatus},
                "AttemptCount" = 0,
                "NextAttemptUtc" = NULL,
                "LeaseOwner" = NULL,
                "LeaseUntilUtc" = NULL,
                "FailedUtc" = NULL,
                "UpdatedUtc" = {nowMs}
            WHERE "Id" = {id}
              AND "Status" = {failedStatus}
            """, cancellationToken).ConfigureAwait(false);
        if (rows != 1)
            return false;

        await _db.Database.ExecuteSqlAsync($"""
            DELETE FROM "ScmWorkOrderReleaseBackoffs"
            WHERE "WorkOrderId" = {id}
            """, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Entfernt einen endgültig fehlgeschlagenen Auftrag atomar und spurenfrei
    /// (bewusste Administrator-Quittierung, z. B. weil das Ereignis obsolet oder die
    /// Nachrüstung bereits erfolgt ist). Nur Aufträge im Endstatus
    /// <see cref="ScmWorkOrderStatus.Failed"/> werden gelöscht — die Bedingung steht
    /// im selben DELETE. Die Administrator-Aktion selbst wird audit-protokolliert
    /// (aufrufender Endpunkt); der Auftrag hinterlässt danach keine Zeile mehr.</summary>
    /// <param name="id">Die Auftrags-Id.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der Auftrag endgültig fehlgeschlagen war
    /// und entfernt wurde.</returns>
    public async Task<bool> DismissFailedAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var failedStatus = ScmWorkOrderStatus.Failed.ToString();
        var rows = await _db.Database.ExecuteSqlAsync($"""
            DELETE FROM "ScmWorkOrders"
            WHERE "Id" = {id}
              AND "Status" = {failedStatus}
            """, cancellationToken).ConfigureAwait(false);
        return rows == 1;
    }

    /// <summary>Listet endgültig fehlgeschlagene Aufträge (Endstatus
    /// <see cref="ScmWorkOrderStatus.Failed"/>) für die Fehlersicht der
    /// Server-Administration, neueste zuerst.</summary>
    /// <param name="maxCount">Die maximale Anzahl zurückgegebener Aufträge.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die endgültig fehlgeschlagenen Aufträge ohne Änderungsverfolgung.</returns>
    public async Task<IReadOnlyList<ScmWorkOrder>> ListTerminalFailedAsync(
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        if (maxCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCount), "Die maximale Anzahl muss positiv sein.");

        return await _db.ScmWorkOrders.AsNoTracking()
            .Where(o => o.Status == ScmWorkOrderStatus.Failed)
            .OrderByDescending(o => o.FailedUtc)
            .ThenByDescending(o => o.UpdatedUtc)
            .Take(maxCount)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Zählt die endgültig fehlgeschlagenen Aufträge (Endstatus
    /// <see cref="ScmWorkOrderStatus.Failed"/>) für die Signalanzeige der Administration.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl endgültig fehlgeschlagener Aufträge.</returns>
    public Task<int> CountTerminalFailedAsync(CancellationToken cancellationToken = default)
        => _db.ScmWorkOrders.CountAsync(o => o.Status == ScmWorkOrderStatus.Failed, cancellationToken);
}
