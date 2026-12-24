using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Scm;

namespace Softwareschmiede.StatusServer.GitHub;

/// <summary>Nachrüstung verpasster Fanout-Aufträge einer Consumer-Art aus den durable
/// gespeicherten Webhook-Rohbelegen (<see cref="GitHubWebhookDelivery"/>). Schließt
/// die Lücke, dass Ereignisse für eine Consumer-Art unsichtbar blieben, obwohl sie ihr
/// zustehen — konkret Ereignisse, die nach der Erstregistrierung eines Tokens dieser
/// Art (frühestens jedoch ab der Bereitstellung des nachrüstungsfähigen Serverstands)
/// eingegangen sind, aber keinen Auftrag der Art erhielten (Server-Ausfall, verlorene
/// Webhook-Zustellung im Einzelfall, Fanout-Lücke).
/// Verbindlicher Horizont: Es wird niemals vor dem effektiven Watermark der Art
/// nachgerüstet — insbesondere niemals bei <c>RepositoryLinkedUtc</c> und niemals für
/// historische Ereignisse (Nutzerentscheidung 2026-12-20/21). Die verwaisten
/// Erprobungsereignisse vom 2026-12-20 liegen vor jedem möglichen Watermark und
/// bleiben damit definitionsgemäß unverarbeitet.
/// Die Nachrüstung ist idempotent: Die consumer-spezifischen Deduplizierungs- und
/// Versionsschlüssel des Auftragsspeichers verhindern Doppelanlagen, sodass der Lauf
/// beliebig oft wiederholt werden kann.
/// Scan-Fortschritt: Jeder Beleg wird je Consumer-Art genau einmal gelesen
/// (persistierte rowid-Hochwassermarke in den Server-Einstellungen). Der Erstlauf
/// nach der Bereitstellung überstreicht die gesamte Vor-Horizont-Historie einmalig;
/// die Intervall-Läufe lesen danach ausschließlich neu eingegangene Belege.
/// Verbleibende fachliche Lücken einmalig fehlgeschlagener Transformationen schließt
/// der Reconciliation-Abgleich als Korrektiv.</summary>
public sealed class GitHubWebhookBackfillService
{
    /// <summary>Seitengröße des Beleg-Scans.</summary>
    public const int ScanPageSize = 200;

    private readonly StatusServerDbContext _db;
    private readonly GitHubWebhookEventTransformer _transformer;
    private readonly ScmWorkOrderStore _workOrders;
    private readonly ScmConsumerKindWatermarkService _watermarks;
    private readonly ILogger<GitHubWebhookBackfillService> _logger;

    /// <summary>Erstellt den Nachrüstungsdienst.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="transformer">Der vorhandene Webhook-Transformer.</param>
    /// <param name="workOrders">Der SCM-neutrale Auftragsspeicher.</param>
    /// <param name="watermarks">Der Watermark-Dienst des Backfill-Horizonts.</param>
    /// <param name="logger">Der Logger.</param>
    public GitHubWebhookBackfillService(
        StatusServerDbContext db,
        GitHubWebhookEventTransformer transformer,
        ScmWorkOrderStore workOrders,
        ScmConsumerKindWatermarkService watermarks,
        ILogger<GitHubWebhookBackfillService> logger)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(transformer);
        ArgumentNullException.ThrowIfNull(workOrders);
        ArgumentNullException.ThrowIfNull(watermarks);
        ArgumentNullException.ThrowIfNull(logger);
        _db = db;
        _transformer = transformer;
        _workOrders = workOrders;
        _watermarks = watermarks;
        _logger = logger;
    }

    /// <summary>Rüstet verpasste Aufträge einer Consumer-Art aus den Rohbelegen nach.
    /// Es werden ausschließlich Belege mit <c>ReceivedUtc</c> ab dem effektiven
    /// Watermark der Art verarbeitet — die Filterbedingung gilt hart auch dann, wenn
    /// der Watermark aus irgendeinem Grund weiter in der Vergangenheit läge als erwartet.</summary>
    /// <param name="consumerKind">Die nachzurüstende Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Zählstatistik des Laufs.</returns>
    public async Task<GitHubWebhookBackfillResult> BackfillConsumerKindAsync(
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken = default)
    {
        var watermark = await _watermarks.GetEffectiveWatermarkAsync(consumerKind, cancellationToken)
            .ConfigureAwait(false);
        if (watermark is null)
        {
            _logger.LogInformation(
                "Fanout-Nachrüstung für {ConsumerKind} übersprungen: kein Bereitstellungs-Watermark gesetzt.",
                consumerKind);
            return new GitHubWebhookBackfillResult(consumerKind, 0, 0, 0, 0, 0, WatermarkApplied: false);
        }

        var scanned = 0;
        var created = 0;
        var unsupported = 0;
        var notReconstructable = 0;
        var alreadyPresent = 0;

        // Scan-Fortschritt je Consumer-Art als persistierter Hochwasser-Cursor der
        // SQLite-rowid: Rohbelege werden niemals gelöscht oder umsortiert (die Retention
        // leert nur Payloads) und die rowid wächst monoton mit der Einfügereihenfolge.
        // Jeder Beleg wird daher je Art genau einmal gelesen — ohne den Cursor würde
        // das 15-Minuten-Intervall den kompletten, stetig wachsenden Bestand erneut
        // scannen und nicht rekonstruierbare Belege 96×/Tag erneut als Warning melden.
        // Ein Abbruch mitten in der Seite lässt den Cursor auf der letzten
        // abgeschlossenen Seite — die Wiederholung ist durch die consumer-spezifische
        // Dedupe idempotent.
        var cursorRowId = await GetScanCursorAsync(consumerKind, cancellationToken).ConfigureAwait(false);
        for (; ; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await _db.Database.SqlQuery<GitHubWebhookBackfillScanRow>($"""
                SELECT "rowid" AS "RowId", "ConnectionId", "DeliveryId", "EventType", "RawPayload", "ReceivedUtc" AS "ReceivedUtcMs"
                FROM "GitHubWebhookDeliveries"
                WHERE "rowid" > {cursorRowId}
                ORDER BY "rowid"
                LIMIT {ScanPageSize}
                """).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (page.Count == 0)
                break;

            var pageMaxRowId = cursorRowId;
            foreach (var delivery in page)
            {
                pageMaxRowId = delivery.RowId;

                // Verbindlicher Horizont: Belege vor dem Watermark werden niemals
                // verarbeitet. Der Filter liegt bewusst in der Verarbeitungsschleife —
                // der Cursor darf auch horizontferne Belege überstreichen, damit der
                // Erstlauf nicht bei jeder Wiederholung die gesamte Vor-Horizont-Historie
                // erneut liest.
                var receivedUtc = DateTimeOffset.FromUnixTimeMilliseconds(delivery.ReceivedUtcMs);
                if (receivedUtc < watermark.Value)
                    continue;

                scanned++;
                if (delivery.RawPayload.Length == 0)
                {
                    // Die Retention leert Payloads nach 30 Tagen — der Beleg liegt dann
                    // zwar im Horizont, kann aber nicht mehr rekonstruiert werden.
                    // Das ist kein lautloser Verlust: Er wird gezählt und einmalig geloggt
                    // (der Scan-Fortschritt streicht ihn danach dauerhaft).
                    notReconstructable++;
                    continue;
                }

                GitHubWebhookTransformationResult transformation;
                try
                {
                    transformation = await _transformer.TransformAsync(
                            delivery.ConnectionId,
                            delivery.EventType,
                            delivery.RawPayload,
                            $"backfill/{delivery.DeliveryId}",
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Einzelne nicht rekonstruierbare Belege (z. B. Installation inzwischen
                    // entfernt) dürfen den Lauf nicht stoppen — gezählt statt lautlos.
                    // Verbleibende fachliche Lücken schließt der Reconciliation-Abgleich.
                    notReconstructable++;
                    _logger.LogWarning(
                        ex,
                        "Fanout-Nachrüstung: Beleg {DeliveryId} (Anbindung {ConnectionId}) konnte für {ConsumerKind} nicht rekonstruiert werden.",
                        delivery.DeliveryId,
                        delivery.ConnectionId,
                        consumerKind);
                    continue;
                }

                if (!transformation.IsSupported || transformation.WorkOrder is null)
                {
                    unsupported++;
                    continue;
                }

                // Persistenzfehler der Auftragsanlage sind potenziell transient und
                // werden bewusst NICHT als „nicht rekonstruierbar" gezählt: Sie brechen
                // den Lauf ab, bevor der Cursor diese Seite überstreicht — der nächste
                // Lauf versucht die Seite erneut.
                var added = await _workOrders.TryAddPendingIfAbsentAsync(
                        transformation.WorkOrder with { ConsumerKind = consumerKind },
                        cancellationToken)
                    .ConfigureAwait(false);
                if (added)
                    created++;
                else
                    alreadyPresent++;
            }

            // Fortschritt erst nach der vollständig verarbeiteten Seite durable
            // fortgeschrieben — ein Abbruch innerhalb der Seite wiederholt sie.
            await SaveScanCursorAsync(consumerKind, pageMaxRowId, cancellationToken).ConfigureAwait(false);
            cursorRowId = pageMaxRowId;

            if (page.Count < ScanPageSize)
                break;
        }

        _logger.LogInformation(
            "Fanout-Nachrüstung für {ConsumerKind} abgeschlossen: {Scanned} Belege ab Watermark {WatermarkUtc} gescannt, {Created} Aufträge nachgerüstet, {AlreadyPresent} bereits vorhanden, {Unsupported} nicht unterstützt, {NotReconstructable} nicht rekonstruierbar.",
            consumerKind,
            scanned,
            watermark.Value,
            created,
            alreadyPresent,
            unsupported,
            notReconstructable);
        return new GitHubWebhookBackfillResult(
            consumerKind, scanned, created, alreadyPresent, unsupported, notReconstructable, WatermarkApplied: true);
    }

    /// <summary>ServerSettings-Schlüssel des Scan-Fortschritts einer Consumer-Art
    /// (rowid-Hochwassermarke des Beleg-Scans).</summary>
    /// <param name="consumerKind">Die Consumer-Art.</param>
    /// <returns>Den Einstellungsschlüssel des Scan-Cursors.</returns>
    public static string ScanCursorKey(ScmWorkOrderConsumerKind consumerKind)
        => $"ScmBackfillScanCursorRowId/{consumerKind}";

    private async Task<long> GetScanCursorAsync(ScmWorkOrderConsumerKind consumerKind, CancellationToken cancellationToken)
    {
        var value = await _db.ServerSettings.AsNoTracking()
            .Where(s => s.Key == ScanCursorKey(consumerKind))
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return long.TryParse(value, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var cursor)
            ? cursor
            : 0L;
    }

    private async Task SaveScanCursorAsync(ScmWorkOrderConsumerKind consumerKind, long rowId, CancellationToken cancellationToken)
    {
        var key = ScanCursorKey(consumerKind);
        var value = rowId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ServerSettings" ("Key", "Value")
            VALUES ({key}, {value})
            ON CONFLICT("Key") DO UPDATE SET "Value" = {value}
            """, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Projektion des rohen Beleg-Scans der Fanout-Nachrüstung. Liest bewusst
/// die physische SQLite-rowid (monoton in Einfügereihenfolge, stabil wegen der
/// rein additiven Tabelle) und den unverarbeiteten Unix-ms-Wert von
/// <c>ReceivedUtc</c> — die Schlüsselset-Paginierung über den Scan-Cursor arbeitet
/// auf den Speicherwerten, nicht auf ORM-Konversionen.</summary>
public sealed class GitHubWebhookBackfillScanRow
{
    /// <summary>Physische SQLite-rowid des Belegs (Scan-Fortschrittsmarke).</summary>
    public long RowId { get; set; }

    /// <summary>Serverseitige Id der GitHub-App-Anbindung.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Normalisierte GitHub-Delivery-Kennung.</summary>
    public string DeliveryId { get; set; } = string.Empty;

    /// <summary>GitHub-Ereignistyp.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Der rohe Request-Body (möglicherweise durch die Retention geleert).</summary>
    public byte[] RawPayload { get; set; } = [];

    /// <summary>UTC-Empfangszeitpunkt als Unix-Millisekunden (Speicherformat).</summary>
    public long ReceivedUtcMs { get; set; }
}

/// <summary>Zählstatistik eines Fanout-Nachrüstungslaufs einer Consumer-Art.</summary>
/// <param name="ConsumerKind">Die nachgerüstete Consumer-Art.</param>
/// <param name="Scanned">Die Anzahl verarbeiteter Belege im Horizont.</param>
/// <param name="Created">Die Anzahl neu persistierter Aufträge.</param>
/// <param name="AlreadyPresent">Die Anzahl fachlich bereits vorhandener Aufträge (Dedupe).</param>
/// <param name="Unsupported">Die Anzahl fachlich nicht unterstützter Belege.</param>
/// <param name="NotReconstructable">Die Anzahl nicht rekonstruierbarer Belege
/// (payload-geleert oder Transformation fehlgeschlagen) — gezählt statt lautlos.</param>
/// <param name="WatermarkApplied">Ob ein Watermark vorlag und der Scan ausgeführt wurde.</param>
public sealed record GitHubWebhookBackfillResult(
    ScmWorkOrderConsumerKind ConsumerKind,
    int Scanned,
    int Created,
    int AlreadyPresent,
    int Unsupported,
    int NotReconstructable,
    bool WatermarkApplied);
