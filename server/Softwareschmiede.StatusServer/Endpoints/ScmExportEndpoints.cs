using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Endpoints;

/// <summary>Administrative Export-Endpunkte für den wiederholbaren Nutzdaten-Export
/// (Schritt 0b der Neuorientierung): die durable gespeicherten GitHub-Webhook-Eingangsbelege
/// und die SCM-Arbeitsauftrags-Ereignisströme als seitenweiser, fortsetzbarer Datenabzug
/// für die lokale Simulation und Vollständigkeitsnachweise.
/// Die Endpunkte sind reine Leser ohne jede Mutation; sie werden ausschließlich über das
/// dedizierte Admin-Maschinentoken (<c>McpAdmin:Token</c>) erreicht — die Rohbelege
/// enthalten private Repository-Inhalte und dürfen niemals über Consumer-Relay-Tokens
/// oder die interaktive Cookie-Session abfließen. Die Absicherung selbst liegt in der
/// Bearer-Middleware der <c>Program.cs</c> (gleiche Schutzart wie der MCP-Update-Trigger).</summary>
internal static class ScmExportEndpoints
{
    private const string BaseRoute = "/api/admin/scm-export";
    private const int DefaultPageSize = 100;

    /// <summary>Verbindliche Obergrenze der Seitengröße — der Export dient der
    /// wiederholbaren Simulation, nicht dem Vollabzug in einem einzelnen Request.</summary>
    internal const int MaximumPageSize = 200;

    /// <summary>Registriert die administrativen SCM-Export-Endpunkte in der HTTP-Pipeline.</summary>
    /// <param name="app">Die Webanwendung.</param>
    internal static void MapScmExportEndpoints(this WebApplication app)
    {
        var group = app.MapGroup(BaseRoute);

        group.MapGet("/deliveries", async (
            HttpContext httpContext,
            StatusServerDbContext db,
            ILoggerFactory loggerFactory,
            DateTimeOffset? since,
            long? afterId,
            int? pageSize,
            CancellationToken cancellationToken) =>
        {
            var effectivePageSize = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaximumPageSize);
            var sinceMs = since?.ToUnixTimeMilliseconds();
            var cursor = afterId ?? 0;

            // Keyset-Paginierung über die physische SQLite-rowid (dasselbe Muster wie
            // der Backfill-Scan): stabil gegenüber gleichzeitigem Neu-Eingang und ohne
            // OFFSET-Kosten. Es wird bewusst eine Zeile mehr gelesen als die Seitengröße —
            // sie entscheidet das complete-Flag ohne leere Nachschlageseite.
            var rows = await db.Database.SqlQuery<ScmExportDeliveryRow>($"""
                SELECT "rowid" AS "RowId", "Id", "ConnectionId", "DeliveryId", "EventType",
                       "RawPayload", "PayloadSha256", "RawPayloadTruncated", "ReceivedUtc" AS "ReceivedUtcMs"
                FROM "GitHubWebhookDeliveries"
                WHERE "rowid" > {cursor}
                  AND ({sinceMs} IS NULL OR "ReceivedUtc" >= {sinceMs})
                ORDER BY "rowid"
                LIMIT {effectivePageSize + 1}
                """).ToListAsync(cancellationToken).ConfigureAwait(false);

            var complete = rows.Count <= effectivePageSize;
            var page = complete ? rows : rows.Take(effectivePageSize).ToList();
            LogExport(loggerFactory, httpContext, "deliveries", since, afterId, effectivePageSize, page.Count);

            return Results.Json(new ScmExportResponse<ScmExportDeliveryItem>(
                page.Select(row => new ScmExportDeliveryItem(
                    row.RowId,
                    row.Id,
                    row.ConnectionId,
                    row.DeliveryId,
                    row.EventType,
                    DateTimeOffset.FromUnixTimeMilliseconds(row.ReceivedUtcMs),
                    row.PayloadSha256,
                    row.RawPayloadTruncated != 0,
                    row.RawPayload.Length,
                    row.RawPayload)).ToArray(),
                complete ? null : new ScmExportContinuation(page[^1].RowId),
                complete));
        });

        group.MapGet("/work-orders", async (
            HttpContext httpContext,
            StatusServerDbContext db,
            ILoggerFactory loggerFactory,
            DateTimeOffset? since,
            long? afterId,
            string? consumerKind,
            int? pageSize,
            CancellationToken cancellationToken) =>
        {
            ScmWorkOrderConsumerKind? kindFilter = null;
            if (!string.IsNullOrWhiteSpace(consumerKind))
            {
                // Der Filter akzeptiert ausschließlich verbindlich definierte Consumer-Arten —
                // ein Tippfehler darf nicht still zur leeren Teilmenge werden, sondern ist
                // ein erkennbarer Aufruffehler.
                if (!Enum.TryParse(consumerKind, ignoreCase: true, out ScmWorkOrderConsumerKind parsed)
                    || !Enum.IsDefined(parsed))
                {
                    return Results.BadRequest(new { error = "consumerKind ist unbekannt." });
                }

                kindFilter = parsed;
            }

            var effectivePageSize = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaximumPageSize);
            // Das since-Kriterium bezieht sich auf den Erstellungszeitpunkt des Auftrags
            // (CreatedUtc) — der Eingangszeitpunkt des Ereignisses im Transportpuffer.
            var sinceMs = since?.ToUnixTimeMilliseconds();
            var kindName = kindFilter?.ToString();
            var cursor = afterId ?? 0;

            var rows = await db.Database.SqlQuery<ScmExportWorkOrderRow>($"""
                SELECT "rowid" AS "RowId", "Id", "ConsumerKind", "Status", "EventType",
                       "ReferenceKind", "ReferenceNumber", "ServerSequence", "EventJson",
                       "EventTimestampUtc" AS "EventTimestampUtcMs", "CreatedUtc" AS "CreatedUtcMs",
                       "UpdatedUtc" AS "UpdatedUtcMs", "CompletedUtc" AS "CompletedUtcMs",
                       "FailedUtc" AS "FailedUtcMs", "NextAttemptUtc" AS "NextAttemptUtcMs",
                       "LeaseOwner", "LeaseUntilUtc" AS "LeaseUntilUtcMs",
                       "AttemptCount", "SourceDeliveryKey"
                FROM "ScmWorkOrders"
                WHERE "rowid" > {cursor}
                  AND ({sinceMs} IS NULL OR "CreatedUtc" >= {sinceMs})
                  AND ({kindName} IS NULL OR "ConsumerKind" = {kindName})
                ORDER BY "rowid"
                LIMIT {effectivePageSize + 1}
                """).ToListAsync(cancellationToken).ConfigureAwait(false);

            var complete = rows.Count <= effectivePageSize;
            var page = complete ? rows : rows.Take(effectivePageSize).ToList();
            LogExport(loggerFactory, httpContext, "work-orders", since, afterId, effectivePageSize, page.Count);

            return Results.Json(new ScmExportResponse<ScmExportWorkOrderItem>(
                page.Select(row => new ScmExportWorkOrderItem(
                    row.RowId,
                    row.Id,
                    row.ConsumerKind,
                    row.Status,
                    row.EventType,
                    row.ReferenceKind,
                    row.ReferenceNumber,
                    row.ServerSequence,
                    DateTimeOffset.FromUnixTimeMilliseconds(row.EventTimestampUtcMs),
                    DateTimeOffset.FromUnixTimeMilliseconds(row.CreatedUtcMs),
                    DateTimeOffset.FromUnixTimeMilliseconds(row.UpdatedUtcMs),
                    row.CompletedUtcMs is { } completedMs ? DateTimeOffset.FromUnixTimeMilliseconds(completedMs) : null,
                    row.FailedUtcMs is { } failedMs ? DateTimeOffset.FromUnixTimeMilliseconds(failedMs) : null,
                    row.NextAttemptUtcMs is { } nextMs ? DateTimeOffset.FromUnixTimeMilliseconds(nextMs) : null,
                    row.LeaseOwner,
                    row.LeaseUntilUtcMs is { } leaseMs ? DateTimeOffset.FromUnixTimeMilliseconds(leaseMs) : null,
                    row.AttemptCount,
                    row.SourceDeliveryKey,
                    // Das gespeicherte Ereignis-JSON wird als eingebettetes JSON-Element
                    // exportiert (nicht doppelt escaped): JsonSerializer.Deserialize
                    // erzeugt ein eigenständiges Element, das System.Text.Json roh in die
                    // Antwort schreibt. Der Auftragsspeicher schreibt ausschließlich
                    // valides JSON — ein Parse-Fehler wäre ein Datenkorruptionsbefund.
                    JsonSerializer.Deserialize<JsonElement>(row.EventJson))).ToArray(),
                complete ? null : new ScmExportContinuation(page[^1].RowId),
                complete));
        });
    }

    /// <summary>Protokolliert den Audit-Eintrag eines Export-Aufrufs analog zum
    /// Update-Trigger-Muster: Der nicht reversible Fingerabdruck des authentifizierten
    /// Admin-Tokens (hinterlegt von der Bearer-Middleware) statt des Klartexts.</summary>
    private static void LogExport(
        ILoggerFactory loggerFactory,
        HttpContext httpContext,
        string resource,
        DateTimeOffset? since,
        long? afterId,
        int pageSize,
        int itemCount)
    {
        var logger = loggerFactory.CreateLogger("Softwareschmiede.StatusServer.Security.ScmExport");
        var fingerprint = httpContext.Items[McpAdminAccessValidator.TokenFingerprintItemKey] as string ?? "unbekannt";
        logger.LogInformation(
            "Audit: SCM-Export {Resource} aufgerufen — Admin-Token {TokenFingerprint}, since {Since}, afterId {AfterId}, pageSize {PageSize}, gelieferte Elemente {ItemCount}, Remote-IP {RemoteIpAddress}.",
            resource,
            fingerprint,
            since?.ToString("O") ?? "keine",
            afterId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "keine",
            pageSize,
            itemCount,
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unbekannt");
    }
}

/// <summary>Scan-Zeile des Beleg-Exports (rowid-basierte Keyset-Paginierung).</summary>
public sealed class ScmExportDeliveryRow
{
    /// <summary>Physische SQLite-rowid des Belegs (Fortsetzungsmarke).</summary>
    public long RowId { get; set; }

    /// <summary>Eindeutige serverseitige Datensatz-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Serverseitige Id der GitHub-App-Anbindung.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>Normalisierte GitHub-Delivery-Kennung.</summary>
    public string DeliveryId { get; set; } = string.Empty;

    /// <summary>GitHub-Ereignistyp.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Der rohe Request-Body (möglicherweise trunkiert oder durch die Retention geleert).</summary>
    public byte[] RawPayload { get; set; } = [];

    /// <summary>SHA-256-Hexdigest der vollständigen Originalpayload.</summary>
    public string PayloadSha256 { get; set; } = string.Empty;

    /// <summary>SQLite-Wahrheitswert der Trunkierung (0/1 im Speicherformat).</summary>
    public long RawPayloadTruncated { get; set; }

    /// <summary>UTC-Empfangszeitpunkt als Unix-Millisekunden (Speicherformat).</summary>
    public long ReceivedUtcMs { get; set; }
}

/// <summary>Scan-Zeile des Arbeitsauftrags-Exports (rowid-basierte Keyset-Paginierung).</summary>
public sealed class ScmExportWorkOrderRow
{
    /// <summary>Physische SQLite-rowid des Auftrags (Fortsetzungsmarke).</summary>
    public long RowId { get; set; }

    /// <summary>Eindeutige serverseitige Auftrags-Id.</summary>
    public Guid Id { get; set; }

    /// <summary>Consumer-Art als Text (Speicherformat der String-Konvertierung).</summary>
    public string ConsumerKind { get; set; } = string.Empty;

    /// <summary>Grober Transportstatus als Text.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>SCM-neutrales logisches Ereignistyp-Kennzeichen.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>Art der fachlichen Ursprungsreferenz als Text.</summary>
    public string ReferenceKind { get; set; } = string.Empty;

    /// <summary>Nummer der fachlichen Ursprungsreferenz.</summary>
    public long ReferenceNumber { get; set; }

    /// <summary>Monotone serverseitige Transportsequenz des logischen Ereignisstroms.</summary>
    public long ServerSequence { get; set; }

    /// <summary>Serialisierte <c>ScmEventObservation</c> im generischen SCM-Modell.</summary>
    public string EventJson { get; set; } = string.Empty;

    /// <summary>Fachlicher UTC-Zeitpunkt des Ereignisses als Unix-Millisekunden.</summary>
    public long EventTimestampUtcMs { get; set; }

    /// <summary>UTC-Erstellungszeitpunkt als Unix-Millisekunden.</summary>
    public long CreatedUtcMs { get; set; }

    /// <summary>UTC-Zeitpunkt der letzten Änderung als Unix-Millisekunden.</summary>
    public long UpdatedUtcMs { get; set; }

    /// <summary>UTC-Endzeitpunkt erfolgreicher Verarbeitung als Unix-Millisekunden.</summary>
    public long? CompletedUtcMs { get; set; }

    /// <summary>UTC-Endzeitpunkt dauerhaft fehlgeschlagener Verarbeitung als Unix-Millisekunden.</summary>
    public long? FailedUtcMs { get; set; }

    /// <summary>Frühester erneuter Fälligkeitszeitpunkt als Unix-Millisekunden.</summary>
    public long? NextAttemptUtcMs { get; set; }

    /// <summary>Besitzer der aktuellen Reservierung.</summary>
    public string? LeaseOwner { get; set; }

    /// <summary>Ablaufzeitpunkt der aktuellen Reservierung als Unix-Millisekunden.</summary>
    public long? LeaseUntilUtcMs { get; set; }

    /// <summary>Anzahl bereits erfolgter Zustellversuche.</summary>
    public long AttemptCount { get; set; }

    /// <summary>Opaque Kennung des providerseitigen Eingangsbelegs.</summary>
    public string? SourceDeliveryKey { get; set; }
}

/// <summary>Fortsetzungsangabe einer unvollständigen Export-Seite.</summary>
/// <param name="AfterId">Die rowid-Fortsetzungsmarke der nächsten Abfrage
/// (als <c>afterId</c>-Parameter erneut zu übergeben).</param>
public sealed record ScmExportContinuation(long AfterId);

/// <summary>Seitenweise Antwort der administrativen Export-Endpunkte.</summary>
/// <param name="Items">Die exportierten Elemente dieser Seite.</param>
/// <param name="Continuation">Die Fortsetzungsangabe der nächsten Seite;
/// <see langword="null"/>, wenn der Abzug vollständig ist.</param>
/// <param name="Complete">Ob mit dieser Seite der vollständige Abzug erreicht ist.</param>
public sealed record ScmExportResponse<TItem>(
    IReadOnlyList<TItem> Items,
    ScmExportContinuation? Continuation,
    bool Complete);

/// <summary>Exportierte Metadaten und Nutzdaten eines Webhook-Eingangsbelegs.</summary>
/// <param name="RowId">Die physische SQLite-rowid (Fortsetzungs- und Diagnosemarke).</param>
/// <param name="Id">Die eindeutige serverseitige Datensatz-Id.</param>
/// <param name="ConnectionId">Die serverseitige Id der GitHub-App-Anbindung.</param>
/// <param name="DeliveryId">Die normalisierte GitHub-Delivery-Kennung.</param>
/// <param name="EventType">Der GitHub-Ereignistyp.</param>
/// <param name="ReceivedUtc">Der UTC-Empfangszeitpunkt der Entgegennahme.</param>
/// <param name="PayloadSha256">Der SHA-256-Hexdigest der vollständigen Originalpayload
/// (vor einer etwaigen Trunkierung gebildet — Integritätsanker des Originals).</param>
/// <param name="RawPayloadTruncated">Ob die exportierte Payload wegen der 256-KiB-Grenze
/// trunkiert ist — trunkierte Belege sind damit im Export eindeutig erkennbar.</param>
/// <param name="SizeBytes">Die Größe der exportierten (möglicherweise trunkierten) Payload in Bytes.</param>
/// <param name="RawPayload">Die gespeicherte Rohpayload. System.Text.Json serialisiert
/// <see cref="byte"/>-Felder vereinbarungsgemäß als Base64 — bewusste Wahl: JSON kennt keine
/// Rohbinärdaten, und Base64 ist der Standard der Serialisierungskonvention dieser Schnittstelle;
/// die Decodierung liegt beim importierenden Simulationswerkzeug.</param>
public sealed record ScmExportDeliveryItem(
    long RowId,
    Guid Id,
    Guid ConnectionId,
    string DeliveryId,
    string EventType,
    DateTimeOffset ReceivedUtc,
    string PayloadSha256,
    bool RawPayloadTruncated,
    int SizeBytes,
    byte[] RawPayload);

/// <summary>Exportierte Zeile eines SCM-Arbeitsauftrags für Abgleich- und
/// Vollständigkeitsnachweise der Ereignisströme.</summary>
/// <param name="RowId">Die physische SQLite-rowid (Fortsetzungs- und Diagnosemarke).</param>
/// <param name="OrderId">Die eindeutige serverseitige Auftrags-Id.</param>
/// <param name="ConsumerKind">Die Consumer-Art als Text.</param>
/// <param name="Status">Der grobe Transportstatus als Text.</param>
/// <param name="EventType">Das SCM-neutrale logische Ereignistyp-Kennzeichen.</param>
/// <param name="ReferenceKind">Die Art der fachlichen Ursprungsreferenz als Text.</param>
/// <param name="ReferenceNumber">Die Nummer der fachlichen Ursprungsreferenz.</param>
/// <param name="ServerSequence">Die monotone Transportsequenz des logischen Ereignisstroms.</param>
/// <param name="EventTimestampUtc">Der fachliche UTC-Zeitpunkt des Ereignisses.</param>
/// <param name="CreatedUtc">Der UTC-Erstellungszeitpunkt des Auftrags.</param>
/// <param name="UpdatedUtc">Der UTC-Zeitpunkt der letzten Auftragsänderung.</param>
/// <param name="CompletedUtc">Der UTC-Endzeitpunkt erfolgreicher Verarbeitung.</param>
/// <param name="FailedUtc">Der UTC-Endzeitpunkt dauerhaft fehlgeschlagener Verarbeitung.</param>
/// <param name="NextAttemptUtc">Der früheste erneute Fälligkeitszeitpunkt.</param>
/// <param name="LeaseOwner">Der Besitzer der aktuellen Reservierung.</param>
/// <param name="LeaseUntilUtc">Der Ablaufzeitpunkt der aktuellen Reservierung.</param>
/// <param name="AttemptCount">Die Anzahl bereits erfolgter Zustellversuche.</param>
/// <param name="SourceDeliveryKey">Die opaque Kennung des providerseitigen Eingangsbelegs.</param>
/// <param name="Event">Die vollinhaltliche Beobachtung als eingebettetes JSON (nicht escaped).</param>
public sealed record ScmExportWorkOrderItem(
    long RowId,
    Guid OrderId,
    string ConsumerKind,
    string Status,
    string EventType,
    string ReferenceKind,
    long ReferenceNumber,
    long ServerSequence,
    DateTimeOffset EventTimestampUtc,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? CompletedUtc,
    DateTimeOffset? FailedUtc,
    DateTimeOffset? NextAttemptUtc,
    string? LeaseOwner,
    DateTimeOffset? LeaseUntilUtc,
    long AttemptCount,
    string? SourceDeliveryKey,
    JsonElement Event);
