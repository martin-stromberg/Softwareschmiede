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
/// beliebig oft wiederholt werden kann.</summary>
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

        // Offset-Paginierung über eine stabile, rein additive Tabelle: Rohbelege werden
        // niemals gelöscht oder umsortiert (die Retention leert nur Payloads), neue
        // Belege ordnen sich zeitlich hinten ein. Etwaige Rennbedingungen sind durch
        // die Idempotenz der Nachrüstung (consumer-spezifische Dedupe) abgesichert.
        for (var offset = 0; ; offset += ScanPageSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await _db.GitHubWebhookDeliveries.AsNoTracking()
                .Where(d => d.ReceivedUtc >= watermark.Value)
                .OrderBy(d => d.ReceivedUtc)
                .ThenBy(d => d.Id)
                .Skip(offset)
                .Take(ScanPageSize)
                .Select(d => new
                {
                    d.ConnectionId,
                    d.DeliveryId,
                    d.EventType,
                    d.RawPayload,
                    d.ReceivedUtc,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (page.Count == 0)
                break;

            foreach (var delivery in page)
            {
                // Defense-in-Depth: Belege vor dem Horizont werden niemals verarbeitet,
                // auch wenn die Abfrage sie ausnahmsweise lieferte.
                if (delivery.ReceivedUtc < watermark.Value)
                    continue;

                scanned++;
                if (delivery.RawPayload.Length == 0)
                {
                    // Die Retention leert Payloads nach 30 Tagen — der Beleg liegt dann
                    // zwar im Horizont, kann aber nicht mehr rekonstruiert werden.
                    // Das ist kein lautloser Verlust: Er wird gezählt und geloggt.
                    notReconstructable++;
                    continue;
                }

                bool added;
                try
                {
                    var transformation = await _transformer.TransformAsync(
                            delivery.ConnectionId,
                            delivery.EventType,
                            delivery.RawPayload,
                            $"backfill/{delivery.DeliveryId}",
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!transformation.IsSupported || transformation.WorkOrder is null)
                    {
                        unsupported++;
                        continue;
                    }

                    added = await _workOrders.TryAddPendingIfAbsentAsync(
                            transformation.WorkOrder with { ConsumerKind = consumerKind },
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
                    notReconstructable++;
                    _logger.LogWarning(
                        ex,
                        "Fanout-Nachrüstung: Beleg {DeliveryId} (Anbindung {ConnectionId}) konnte für {ConsumerKind} nicht rekonstruiert werden.",
                        delivery.DeliveryId,
                        delivery.ConnectionId,
                        consumerKind);
                    continue;
                }

                if (added)
                    created++;
                else
                    alreadyPresent++;
            }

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
