using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Eingabedaten für die durable Aufnahme eines normalisierten Ereignisses in den
/// projektbezogenen Ereignisspeicher.</summary>
/// <param name="EventKey">Deduplizierungsschlüssel des Ereignisses.</param>
/// <param name="EventType">Roher Ereignistyp (<c>event.action</c>).</param>
/// <param name="Kind">Normalisierte logische Ereignisart.</param>
/// <param name="NormalizedPayload">Normalisiertes Ereignis als JSON.</param>
/// <param name="OccurredUtc">Fachlicher Zeitpunkt des Ereignisses.</param>
/// <param name="RawPayload">Optionale Rohpayload (wird bei Überschreitung auf 256 KiB trunkiert).</param>
/// <param name="ServerSequence">Serverseitige Transportsequenz als Herkunfts-/Korrelationsfeld.</param>
/// <param name="DeliveryId">Zustellungs-ID des Webhooks soweit vorhanden.</param>
public sealed record ProjectOrchestrationEventInput(
    string EventKey,
    string EventType,
    string Kind,
    string NormalizedPayload,
    DateTimeOffset OccurredUtc,
    string? RawPayload = null,
    long? ServerSequence = null,
    string? DeliveryId = null);

/// <summary>Ergebnis der Aufnahme eines Ereignisses in den projektbezogenen Speicher.</summary>
/// <param name="Event">Der vorhandene oder neu aufgenommene Eintrag.</param>
/// <param name="IsDuplicate"><see langword="true"/>, wenn der EventKey bereits durable vorlag
/// (idempotente Aufnahme, keine Doppelverarbeitung).</param>
public sealed record ProjectOrchestrationEventIngestResult(ProjectOrchestrationEvent Event, bool IsDuplicate);

/// <summary>Projektbezogener durabler Ereignisspeicher der Orchestrierung. Hält normalisierte
/// Ereignisse verlustfrei vor der Zustellung vor, vergibt die lokale monotone, lückenlose
/// Zustellsequenz je Projekt und führt den Zustell-Batch-Lifecycle
/// (vorgehalten → zugestellt → in Verarbeitung → abgeschlossen). Alle Schreiboperationen erfolgen
/// in SQLite-Transaktionen; SQLite serialisiert Schreiber datenbankweit, sodass die Sequenzvergabe
/// über <c>MAX(LocalSequence)+1</c> innerhalb der Transaktion lückenlos bleibt und der
/// Unique-Index <c>(ProjectId, LocalSequence)</c> als datenbankseitiger Rückhalt dient.</summary>
public sealed class ProjectOrchestrationEventStore(SoftwareschmiedeDbContext db, ILogger<ProjectOrchestrationEventStore> logger)
{
    /// <summary>Maximale durable Größe der Rohpayload je Ereignis in UTF-8-Bytes (256 KiB).</summary>
    public const int MaximumRawPayloadUtf8Bytes = 256 * 1024;

    /// <summary>Nimmt ein normalisiertes Ereignis durable in den projektbezogenen Speicher auf.
    /// Bereits vorhandene EventKeys sind eine idempotente Aufnahme ohne Doppelverarbeitung.
    /// Rohpayloads über 256 KiB werden trunkiert — mit <c>RawPayloadTruncated = true</c> und dem
    /// SHA-256-Hash der vollständigen Originalpayload, der vor der Trunkierung gebildet wird.</summary>
    public async Task<ProjectOrchestrationEventIngestResult> IngestAsync(
        Guid projectId, ProjectOrchestrationEventInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.EventKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.NormalizedPayload);
        if (input.EventKey.Length > 700)
            throw new InvalidOperationException("Der EventKey überschreitet die zulässige Länge von 700 Zeichen.");
        OrchestrationPromptValidator.ValidateIdentifier(input.DeliveryId, nameof(input.DeliveryId));

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var existing = await db.ProjectOrchestrationEvents
            .FirstOrDefaultAsync(x => x.ProjectId == projectId && x.EventKey == input.EventKey, ct);
        if (existing is not null)
        {
            await transaction.CommitAsync(ct);
            return new ProjectOrchestrationEventIngestResult(existing, true);
        }

        var currentMax = await db.ProjectOrchestrationEvents
            .Where(x => x.ProjectId == projectId)
            .Select(x => (long?)x.LocalSequence)
            .MaxAsync(ct);
        var nextSequence = (currentMax ?? 0) + 1;

        var (rawPayload, truncated, hash) = PrepareRawPayload(input.RawPayload);
        var now = DateTimeOffset.UtcNow;
        var entry = new ProjectOrchestrationEvent
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            LocalSequence = nextSequence,
            ServerSequence = input.ServerSequence,
            EventKey = input.EventKey,
            EventType = input.EventType ?? string.Empty,
            Kind = input.Kind ?? string.Empty,
            DeliveryId = input.DeliveryId,
            NormalizedPayload = input.NormalizedPayload,
            RawPayload = rawPayload,
            RawPayloadTruncated = truncated,
            RawPayloadSha256 = hash,
            OccurredUtc = input.OccurredUtc,
            IngestedUtc = now,
            Status = ProjectOrchestrationEventStatus.Pending,
        };

        db.ProjectOrchestrationEvents.Add(entry);
        var markerExists = await db.ProjectOrchestrationProcessedEventMarkers
            .AnyAsync(x => x.ProjectId == projectId && x.EventKey == input.EventKey, ct);
        if (!markerExists)
        {
            // Die inhaltsfreie Verarbeitungsmarke entsteht atomar mit der payloadtragenden
            // durable Aufnahme. Sie ist der einzige retentionfeste Beleg, dass genau dieses
            // Ereignis bereits smart verarbeitet wurde; die fachliche Ereigniszeile darf
            // später gelöscht werden, ohne den Neuverarbeitungsschutz zu verlieren.
            db.ProjectOrchestrationProcessedEventMarkers.Add(new ProjectOrchestrationProcessedEventMarker
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                EventKey = input.EventKey,
                DeliveryId = input.DeliveryId,
                ServerSequence = input.ServerSequence,
                IngestedUtc = now,
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogDebug("Orchestrierungsereignis {EventKey} für Projekt {ProjektId} mit lokaler Sequenz {Sequenz} durable aufgenommen.",
            input.EventKey, projectId, entry.LocalSequence);
        return new ProjectOrchestrationEventIngestResult(entry, false);
    }

    /// <summary>Listet die Ereignisse eines Projekts in der Reihenfolge der lokalen Zustellsequenz,
    /// optional ausschließlich hinter einer bereits zugestellten Sequenzmarke.</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationEvent>> ListAfterSequenceAsync(
        Guid projectId, long afterSequence = 0, int maxCount = 100, CancellationToken ct = default)
        => await db.ProjectOrchestrationEvents.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.LocalSequence > afterSequence)
            .OrderBy(x => x.LocalSequence)
            .Take(maxCount)
            .ToListAsync(ct);

    /// <summary>Liefert die aktuelle höchste vergebene lokale Zustellsequenz eines Projekts (0 ohne Ereignisse).</summary>
    public async Task<long> GetCurrentSequenceAsync(Guid projectId, CancellationToken ct = default)
        => await db.ProjectOrchestrationEvents.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .Select(x => (long?)x.LocalSequence)
            .MaxAsync(ct) ?? 0;

    /// <summary>Listet rein lesend die für eine Warteschlangenansicht relevanten Ereignisse eines
    /// Projekts: den aktuell zugestellten oder verarbeiteten Batch sowie die noch vorgehaltenen
    /// Ereignisse. Aktive Einträge stehen vor wartenden, innerhalb beider Gruppen bleibt die lokale
    /// Zustellsequenz die fachliche Ordnung. Die Abfrage verändert weder Batch-Lifecycle noch
    /// Dedupe oder Zustellreihenfolge.</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationEvent>> ListQueueVisibleAsync(
        Guid projectId, int maxCount = 100, CancellationToken ct = default)
        => await db.ProjectOrchestrationEvents.AsNoTracking()
            .Where(x => x.ProjectId == projectId
                && (x.Status == ProjectOrchestrationEventStatus.Pending
                    || x.Status == ProjectOrchestrationEventStatus.Delivered
                    || x.Status == ProjectOrchestrationEventStatus.Processing))
            .OrderBy(x => x.Status == ProjectOrchestrationEventStatus.Pending ? 1 : 0)
            .ThenBy(x => x.LocalSequence)
            .Take(maxCount)
            .ToListAsync(ct);

    /// <summary>Verbindliche maximale Anzahl von Ereignissen je Zustell-Batch.</summary>
    public const int MaximumBatchEvents = 32;

    /// <summary>Verbindliches maximales Byte-Budget normalisierten JSONs je Zustell-Batch (1 MiB).</summary>
    public const int MaximumBatchNormalizedPayloadUtf8Bytes = 1024 * 1024;

    /// <summary>Rein lesender Momentaufnahme der aktuell zustellbaren Pending-Ereignisse für
    /// die zeitlich begrenzte Sammelfenster-Entscheidung des Zustell-Hosts. Der Snapshot ändert
    /// keinen Lifecycle-Status; die eigentliche Batchbildung bleibt ausschließlich der
    /// transaktionale <see cref="CreateDeliveryBatchAsync(Guid, int, int, CancellationToken, bool)"/>-Pfad.</summary>
    /// <param name="Count">Anzahl aktuell zustellbarer Pending-Ereignisse.</param>
    /// <param name="OldestIngestedUtc">Durable Aufnahmezeitpunkt des ältesten zustellbaren Pending-Ereignisses.</param>
    public sealed record PendingBatchingSnapshot(int Count, DateTimeOffset OldestIngestedUtc);

    /// <summary>Liest Anzahl und ältesten Aufnahmezeitpunkt der aktuell zustellbaren
    /// Pending-Ereignisse eines Projekts. Die Filterlogik entspricht der späteren Batchbildung;
    /// insbesondere berücksichtigt <paramref name="recoveryOnly"/> denselben Ausschluss neuer,
    /// niemals zugestellter Pending-Ereignisse im kontrollierten Abschluss.</summary>
    public async Task<PendingBatchingSnapshot?> GetPendingBatchingSnapshotAsync(
        Guid projectId, bool recoveryOnly = false, CancellationToken ct = default)
    {
        var query = db.ProjectOrchestrationEvents.AsNoTracking()
            .Where(x => x.ProjectId == projectId && x.Status == ProjectOrchestrationEventStatus.Pending);
        if (recoveryOnly)
        {
            query = query.Where(x => x.ProcessingError == RedeliveryUncertaintyMarker);
        }

        var count = await query.CountAsync(ct);
        if (count == 0)
        {
            return null;
        }

        var oldestIngestedUtc = await query
            .OrderBy(x => x.LocalSequence)
            .Select(x => x.IngestedUtc)
            .FirstAsync(ct);
        return new PendingBatchingSnapshot(count, oldestIngestedUtc);
    }

    /// <summary>Durable Wiederzustellungsmarkierung am Ereignis: Eine frühere Zustellung wurde
    /// nicht quittiert oder der Verarbeitungsstand ist nach einem Neustart ungeklärt — die
    /// Wiederzustellung erhält deshalb verbindlich den Recovery-Hinweis auf mögliche
    /// Teilbarbeitung. Die Markierung überlebt App-Neustarts (durable statt flüchtig) und wird
    /// beim erfolgreichen Abschluss des Batches wieder entfernt.</summary>
    public const string RedeliveryUncertaintyMarker =
        "Wiederzustellung mit ungeklärtem Verarbeitungsstand: Eine frühere Zustellung wurde nicht quittiert oder endete ohne Abschluss.";

    /// <summary>Bildet einen Zustell-Batch über den ältesten noch vorgehaltenen Ereignissen eines
    /// Projekts: weist die Batch-ID zu und markiert die Ereignisse als zugestellt.
    /// Die Batchbildung erfolgt strikt in der Reihenfolge der lokalen Zustellsequenz.</summary>
    /// <param name="projectId">Das Projekt.</param>
    /// <param name="maxEvents">Maximale Ereignisanzahl des Batches (verbindlich höchstens 32).</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <param name="recoveryOnly"><see langword="true"/> bündelt ausschließlich früher bereits
    /// zugestellte und wegen ungeklärtem Verarbeitungsstand zurückgestellte Ereignisse erneut;
    /// niemals zugestellte Pending-Ereignisse bleiben ausgeschlossen.</param>
    /// <returns>Die Batch-ID samt zugestellten Ereignissen; leer, wenn nichts vorgehalten wird.</returns>
    public Task<(Guid? BatchId, IReadOnlyList<ProjectOrchestrationEvent> Events)> CreateDeliveryBatchAsync(
        Guid projectId, int maxEvents = MaximumBatchEvents, CancellationToken ct = default, bool recoveryOnly = false)
        => CreateDeliveryBatchAsync(projectId, maxEvents, MaximumBatchNormalizedPayloadUtf8Bytes, ct, recoveryOnly);

    /// <summary>Bildet einen Zustell-Batch unter Einhaltung beider verbindlicher Batchgrenzen:
    /// höchstens <paramref name="maxEvents"/> Ereignisse und höchstens
    /// <paramref name="maxNormalizedPayloadUtf8Bytes"/> UTF-8-Bytes summierter normalisierter
    /// Payloads. Überschreitet das nächste vorgehaltene Ereignis das verbleibende Byte-Budget,
    /// endet der Batch davor — mehrere Batches entstehen so in der Reihenfolge der lokalen
    /// Zustellsequenz. Ein einzelnes übergroßes erstes Ereignis bildet als definierte Ausnahme
    /// einen Eigenbatch, damit die Zustellung niemals verklemmt.</summary>
    public async Task<(Guid? BatchId, IReadOnlyList<ProjectOrchestrationEvent> Events)> CreateDeliveryBatchAsync(
        Guid projectId, int maxEvents, int maxNormalizedPayloadUtf8Bytes, CancellationToken ct = default, bool recoveryOnly = false)
    {
        var outcome = await CreateDeliveryBatchCoreAsync(projectId, maxEvents, maxNormalizedPayloadUtf8Bytes, collectionWindow: null, ct, recoveryOnly).ConfigureAwait(false);
        return (outcome.BatchId, outcome.Events);
    }

    /// <summary>Ergebnis der fensterbewussten Batchbildung: neben Batch-ID und Ereignissen der
    /// Vermerk, ob die Bildung ausschließlich wegen des noch laufenden Sammelfensters des ältesten
    /// frischen Ereignisses unterblieben ist (die Ereignisse bleiben dann unverändert vorgehalten).</summary>
    public sealed record DeliveryBatchCreation(
        Guid? BatchId,
        IReadOnlyList<ProjectOrchestrationEvent> Events,
        bool WithheldByCollectionWindow);

    /// <summary>Fensterbewusste Batchbildung für den Zustell-Host: Die Entscheidung, ob das
    /// Sammelfenster des ältesten frischen Ereignisses bereits abgelaufen ist, fällt atomar in
    /// derselben Transaktion wie die eigentliche Batchbildung. Ohne diese Kopplung kann ein
    /// Ereignis, dessen durable Aufnahme in die Lücke zwischen der vorgelagerten Fensterbewertung
    /// und der Batchbildung fällt, das Fenster vollständig umgehen und sofort als Einzelbatch
    /// zugestellt werden — auf hochparallelen Maschinen ein reell beobachtbarer Vertragsbruch
    /// der Burst-Sammelgarantie. Besteht der Kandidatenbestand aus Arbeit, deren ältestes
    /// Ereignis noch im Fenster liegt, wird kein Batch gebildet; ein gemischter Bestand mit
    /// bereits gealtertem ältestem Ereignis wird dagegen vollständig gebündelt, weil das Fenster
    /// dieses Bestands bereits abgelaufen ist und frische Folgeereignisse definitionsgemäß zum
    /// selben Burst gehören.</summary>
    public async Task<DeliveryBatchCreation> CreateDeliveryBatchWithCollectionWindowAsync(
        Guid projectId,
        int maxEvents,
        int maxNormalizedPayloadUtf8Bytes,
        TimeSpan collectionWindow,
        CancellationToken ct = default,
        bool recoveryOnly = false)
        => await CreateDeliveryBatchCoreAsync(projectId, maxEvents, maxNormalizedPayloadUtf8Bytes, collectionWindow, ct, recoveryOnly).ConfigureAwait(false);

    private async Task<DeliveryBatchCreation> CreateDeliveryBatchCoreAsync(
        Guid projectId, int maxEvents, int maxNormalizedPayloadUtf8Bytes, TimeSpan? collectionWindow, CancellationToken ct, bool recoveryOnly)
    {
        if (maxEvents is < 1 or > MaximumBatchEvents)
            throw new InvalidOperationException("Ein Ereignis-Batch umfasst verbindlich höchstens 32 Ereignisse.");
        if (maxNormalizedPayloadUtf8Bytes < 1)
            throw new InvalidOperationException("Das Byte-Budget eines Ereignis-Batches muss positiv sein.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Projektbezogener Schalter, erneut gelesen innerhalb derselben Transaktion wie die
        // eigentliche Batchbildung: Der vorgelagerte Enabled-Gate des Zustell-Hosts
        // (PrepareNextDeliveryAsync) und die Batchbildung liegen SQLite-Roundtrips auseinander;
        // fällt eine Deaktivierung in diese Lücke, würden Ereignisse eines inzwischen
        // deaktivierten Projekts dennoch gebündelt und zugestellt — ein Vertragsbruch der
        // Schalter-Semantik (TOCTOU). Weil SQLite Schreiber datenbankweit serialisiert, ist die
        // hier transaktionsintern gelesene Schalterstellung zur Batchbildung lückenlos
        // serialisierbar: Entweder die Deaktivierung ist vor diesem Snapshot wirksam geworden
        // (dann wird nicht gebündelt), oder die Batchbildung ordnet sich serialisierbar vor der
        // Deaktivierung ein (dann ist die Zustellung zulässig). Der Bestand bleibt im
        // Sperrfall unverändert vorgehalten und wird nach einer Reaktivierung sequenzgetreu
        // fortgesetzt — analog zur Sammelfenster-Unterdrückung weiter unten.
        // Die Prüfung gilt ausnahmslos auch für Recovery-Batches des kontrollierten Abschlusses:
        // Der Enabled-Gate des Hosts unterscheidet dort bewusst nicht (die Schalter-Sperre greift
        // „auch für Wiederzustellungen mit ungeklärtem Verarbeitungsstand"); ein davon abweichender
        // transaktionaler Rückhalt würde genau im Race-Fenster Zustellungen freigeben, die der
        // vorgelagerte Gate deterministisch verweigert. Der reguläre Abschluss bleibt unverändert
        // möglich, weil der Moduswechsel den projektbezogenen Schalter nicht verändert.
        // Fehlt der Projektdatensatz, gilt fail-safe „deaktiviert" (bool-Projektion ohne Treffer).
        var projectEnabled = await db.Projects
            .Where(x => x.Id == projectId)
            .Select(x => x.SmartOrchestrationEnabled)
            .FirstOrDefaultAsync(ct);
        if (!projectEnabled)
        {
            await transaction.CommitAsync(ct);
            return new DeliveryBatchCreation(null, [], false);
        }

        // Mehr Kandidaten laden als der Batch maximal umfasst, damit das Byte-Budget
        // sequenzgetreu ausgeschöpft werden kann, ohne kleinere Folgeereignisse vorzuziehen.
        var query = db.ProjectOrchestrationEvents
            .Where(x => x.ProjectId == projectId && x.Status == ProjectOrchestrationEventStatus.Pending);
        if (recoveryOnly)
        {
            // Im kontrollierten Abschluss dürfen ausschließlich früher bereits zugestellte und
            // wegen ungeklärtem Verarbeitungsstand zurückgestellte Ereignisse erneut gebündelt
            // werden. Neue, niemals zugestellte Pending-Ereignisse bleiben strikt ausgeschlossen.
            query = query.Where(x => x.ProcessingError == RedeliveryUncertaintyMarker);
        }
        var candidates = await query
            .OrderBy(x => x.LocalSequence)
            .Take(maxEvents)
            .ToListAsync(ct);
        var pending = new List<ProjectOrchestrationEvent>();
        var budget = 0;
        foreach (var candidate in candidates)
        {
            var size = Encoding.UTF8.GetByteCount(candidate.NormalizedPayload ?? string.Empty);
            if (pending.Count > 0 && budget + size > maxNormalizedPayloadUtf8Bytes)
                break;
            pending.Add(candidate);
            budget += size;
            if (budget >= maxNormalizedPayloadUtf8Bytes)
                break;
        }

        if (pending.Count == 0)
        {
            await transaction.CommitAsync(ct);
            return new DeliveryBatchCreation(null, [], false);
        }

        var now = DateTimeOffset.UtcNow;
        if (!recoveryOnly && collectionWindow.HasValue && collectionWindow.Value > TimeSpan.Zero
            && candidates.Count < maxEvents
            && pending[0].IngestedUtc.Add(collectionWindow.Value) > now)
        {
            // Das älteste ausgewählte Ereignis (erster Kandidat der lokalen Zustellsequenz) liegt
            // noch innerhalb seines Sammelfensters: Der Batch wird atomar mit dieser Feststellung
            // nicht gebildet, damit kein frisches Ereignis das Fenster über die Lücke zwischen
            // vorgelagerter Fensterbewertung und Batchbildung umgehen kann. Der Bestand bleibt
            // unverändert vorgehalten; der Zustell-Host bewertet die verbleibende Fensterdauer
            // erneut und bildet den Batch nach dem festen, nicht gleitenden Deadline-Ende.
            await transaction.CommitAsync(ct);
            return new DeliveryBatchCreation(null, [], true);
        }

        var batchId = Guid.NewGuid();
        foreach (var entry in pending)
        {
            entry.BatchId = batchId;
            entry.Status = ProjectOrchestrationEventStatus.Delivered;
            entry.DeliveredUtc = now;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogDebug("Zustell-Batch {BatchId} für Projekt {ProjektId} mit {Anzahl} Ereignissen gebildet.", batchId, projectId, pending.Count);
        return new DeliveryBatchCreation(batchId, pending, false);
    }

    /// <summary>Markiert alle Ereignisse eines Zustell-Batches als in Verarbeitung.</summary>
    public async Task MarkBatchProcessingAsync(Guid batchId, CancellationToken ct = default)
    {
        var entries = await db.ProjectOrchestrationEvents
            .Where(x => x.BatchId == batchId && x.Status == ProjectOrchestrationEventStatus.Delivered)
            .ToListAsync(ct);
        foreach (var entry in entries)
        {
            entry.Status = ProjectOrchestrationEventStatus.Processing;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Markiert alle Ereignisse eines Zustell-Batches als abgeschlossen.</summary>
    /// <param name="batchId">Die Batch-ID.</param>
    /// <param name="processingError">Optionale Verarbeitungsdiagnose, die an den Ereignissen vermerkt wird.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public async Task CompleteBatchAsync(Guid batchId, string? processingError = null, CancellationToken ct = default)
    {
        var entries = await db.ProjectOrchestrationEvents
            .Where(x => x.BatchId == batchId
                        && (x.Status == ProjectOrchestrationEventStatus.Delivered || x.Status == ProjectOrchestrationEventStatus.Processing))
            .ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in entries)
        {
            entry.Status = ProjectOrchestrationEventStatus.Completed;
            entry.CompletedUtc = now;
            entry.ProcessingError = processingError;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Setzt alle nicht abgeschlossenen Ereignisse eines Zustell-Batches wieder auf
    /// vorgehalten zurück: Die Zustellung war nicht quittiert (kein bestätigter Prompt-Frame)
    /// oder der Verarbeitungsstand ist nach einem kontrollierten Neuaufbau ungeklärt.
    /// Batch-Zuordnung und Zustellzeitpunkt werden entfernt, damit die Ereignisse erneut
    /// sequenzgeordnet gebündelt werden können; die durable Wiederzustellungsmarkierung
    /// (<see cref="RedeliveryUncertaintyMarker"/>) sichert den Recovery-Hinweis auch über
    /// App-Neustarts hinweg.</summary>
    /// <param name="batchId">Die Batch-ID.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die Anzahl der zurückgesetzten Ereignisse.</returns>
    public async Task<int> ResetBatchToPendingAsync(Guid batchId, CancellationToken ct = default)
    {
        var entries = await db.ProjectOrchestrationEvents
            .Where(x => x.BatchId == batchId
                        && (x.Status == ProjectOrchestrationEventStatus.Delivered || x.Status == ProjectOrchestrationEventStatus.Processing))
            .ToListAsync(ct);
        foreach (var entry in entries)
        {
            entry.Status = ProjectOrchestrationEventStatus.Pending;
            entry.BatchId = null;
            entry.DeliveredUtc = null;
            entry.ProcessingError = RedeliveryUncertaintyMarker;
        }

        await db.SaveChangesAsync(ct);
        return entries.Count;
    }

    /// <summary>Setzt sämtliche nicht abgeschlossenen Ereignisse eines Projekts (Status zugestellt
    /// oder in Verarbeitung) wieder auf vorgehalten zurück — ausschließlich im Recovery-Pfad
    /// (App-Neustart, kontrollierter Neuaufbau der Session). Bereits abgeschlossene Ereignisse
    /// bleiben unberührt und werden niemals erneut zugestellt. Wie bei der Batch-Rückstellung
    /// tragen die Ereignisse fortan die durable Wiederzustellungsmarkierung
    /// (<see cref="RedeliveryUncertaintyMarker"/>).</summary>
    /// <param name="projectId">Das Projekt.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die Anzahl der zurückgesetzten Ereignisse.</returns>
    public async Task<int> ResetUnfinishedToPendingAsync(Guid projectId, CancellationToken ct = default)
    {
        var entries = await db.ProjectOrchestrationEvents
            .Where(x => x.ProjectId == projectId
                        && (x.Status == ProjectOrchestrationEventStatus.Delivered || x.Status == ProjectOrchestrationEventStatus.Processing))
            .ToListAsync(ct);
        foreach (var entry in entries)
        {
            entry.Status = ProjectOrchestrationEventStatus.Pending;
            entry.BatchId = null;
            entry.DeliveredUtc = null;
            entry.ProcessingError = RedeliveryUncertaintyMarker;
        }

        await db.SaveChangesAsync(ct);
        return entries.Count;
    }

    /// <summary>Liefert den Verarbeitungsstand eines Projekts als Anzahl je Lifecycle-Status.</summary>
    public async Task<IReadOnlyDictionary<ProjectOrchestrationEventStatus, int>> GetProcessingStateAsync(
        Guid projectId, CancellationToken ct = default)
    {
        var groups = await db.ProjectOrchestrationEvents.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .GroupBy(x => x.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return groups.ToDictionary(x => x.Key, x => x.Count);
    }

    /// <summary>Retention-fähige Löschung abgeschlossener Ereignisse, deren Verarbeitung vor dem
    /// angegebenen Zeitpunkt abgeschlossen wurde.</summary>
    public async Task<int> DeleteCompletedBeforeAsync(Guid projectId, DateTimeOffset completedBeforeUtc, CancellationToken ct = default)
        => await db.ProjectOrchestrationEvents
            .Where(x => x.ProjectId == projectId
                        && x.Status == ProjectOrchestrationEventStatus.Completed
                        && x.CompletedUtc < completedBeforeUtc)
            .ExecuteDeleteAsync(ct);

    /// <summary>Bereitet die durable Rohpayload-Ablage vor: SHA-256-Hash der vollständigen
    /// Originalpayload (vor der Trunkierung) sowie Trunkierung auf 256 KiB UTF-8 ohne
    /// Zeichenbruch (Multibyte-Sequenzen werden nicht zerrissen).</summary>
    internal static (string? Payload, bool Truncated, string? Sha256) PrepareRawPayload(string? rawPayload)
    {
        if (rawPayload is null)
        {
            return (null, false, null);
        }

        var bytes = Encoding.UTF8.GetBytes(rawPayload);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (bytes.Length <= MaximumRawPayloadUtf8Bytes)
        {
            return (rawPayload, false, hash);
        }

        // Auf Zeichengrenze trunkieren: Ist das erste ausgeschlossene Byte ein Fortsetzungsbyte
        // (10xxxxxx), liegt der Schnitt mitten in einer Mehrbyte-Sequenz. Das Zurückgehen bis zum
        // Lead-Byte der Sequenz schließt diese vollständig aus, weil alles ab dem Lead-Byte
        // verworfen wird — die trunkierte Payload bleibt gültiges UTF-8 ohne Zeichenbruch.
        var cutLength = MaximumRawPayloadUtf8Bytes;
        while (cutLength > 0 && (bytes[cutLength] & 0xC0) == 0x80)
        {
            cutLength--;
        }

        var text = Encoding.UTF8.GetString(bytes.AsSpan(0, cutLength));
        return (text, true, hash);
    }
}
