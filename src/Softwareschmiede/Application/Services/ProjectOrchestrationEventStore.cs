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

    /// <summary>Bildet einen Zustell-Batch über den ältesten noch vorgehaltenen Ereignissen eines
    /// Projekts: weist die Batch-ID zu und markiert die Ereignisse als zugestellt.
    /// Die Batchbildung erfolgt strikt in der Reihenfolge der lokalen Zustellsequenz.</summary>
    /// <param name="projectId">Das Projekt.</param>
    /// <param name="maxEvents">Maximale Ereignisanzahl des Batches (verbindlich höchstens 32).</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die Batch-ID samt zugestellten Ereignissen; leer, wenn nichts vorgehalten wird.</returns>
    public async Task<(Guid? BatchId, IReadOnlyList<ProjectOrchestrationEvent> Events)> CreateDeliveryBatchAsync(
        Guid projectId, int maxEvents = 32, CancellationToken ct = default)
    {
        if (maxEvents is < 1 or > 32)
            throw new InvalidOperationException("Ein Ereignis-Batch umfasst verbindlich höchstens 32 Ereignisse.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var pending = await db.ProjectOrchestrationEvents
            .Where(x => x.ProjectId == projectId && x.Status == ProjectOrchestrationEventStatus.Pending)
            .OrderBy(x => x.LocalSequence)
            .Take(maxEvents)
            .ToListAsync(ct);
        if (pending.Count == 0)
        {
            await transaction.CommitAsync(ct);
            return (null, []);
        }

        var batchId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in pending)
        {
            entry.BatchId = batchId;
            entry.Status = ProjectOrchestrationEventStatus.Delivered;
            entry.DeliveredUtc = now;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogDebug("Zustell-Batch {BatchId} für Projekt {ProjektId} mit {Anzahl} Ereignissen gebildet.", batchId, projectId, pending.Count);
        return (batchId, pending);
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
    {
        var entries = await db.ProjectOrchestrationEvents
            .Where(x => x.ProjectId == projectId
                        && x.Status == ProjectOrchestrationEventStatus.Completed
                        && x.CompletedUtc < completedBeforeUtc)
            .ToListAsync(ct);
        db.ProjectOrchestrationEvents.RemoveRange(entries);
        await db.SaveChangesAsync(ct);
        return entries.Count;
    }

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
