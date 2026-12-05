using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Atomare Inboxaufnahme, Wiederholungsplanung und instanzübergreifende Aufgabenleases.</summary>
/// <param name="db">Datenbankkontext.</param>
/// <param name="notifier">Benachrichtigt Ansichten über dauerhafte Änderungen.</param>
/// <param name="time">Zeitquelle.</param>
/// <param name="startCheckTrigger">Optionaler Auslöser der SCM-Startprüfung; wird bei
/// einer durch die Verzögerungsdirektive gesetzten Aufgabenpause benachrichtigt.</param>
public sealed class ScmEventStore(SoftwareschmiedeDbContext db, ScmEventChangeNotifier notifier, TimeProvider time,
    ScmStartCheckTrigger? startCheckTrigger = null)
{
    /// <summary>Diagnose für Referenzen, die mehreren Aufgaben zugeordnet werden könnten.</summary>
    public const string AmbiguousAssignmentDiagnostic = "Mehrdeutige Zuordnung zu Aufgaben";
    /// <summary>Diagnose für Referenzen ohne zuordenbare lokale Aufgabe.</summary>
    public const string UnassignedDiagnostic = "Keine Aufgabe zugeordnet";
    /// <summary>Diagnose eines leeren Assign-Batches: Die Quelle lieferte keine verwertbare
    /// Referenzbeschreibung — der pluginseitige Watermark-Vorfilter hat sie verworfen
    /// (ihr Textstand liegt nach dem Watermark). Eine remote nicht lesbare Beschreibung
    /// erzeugt dagegen einen Permanent-Fehler am Quellen-Checkpoint, keinen leeren Batch.
    /// Bewusst generischer als <see cref="ScmEventValidationService.AssignEmptyDescriptionRejection"/>:
    /// Eine tatsächlich leere Beschreibung trifft als Beobachtung mit leerem Text ein und wird
    /// je Beobachtung abgelehnt, ein gänzlich leerer Batch hat andere Ursachen.</summary>
    public const string EmptyDescriptionBatchDiagnostic = "Keine verwertbare Referenzbeschreibung";
    /// <summary>Präfix der Routine-Verwerfungsdiagnose verworfener Fremd-Notifications; löst keinen
    /// Unterbrechungshinweis in der SCM-Ereignisübersicht aus.</summary>
    public const string InboxDiscardDiagnosticPrefix = "Inbox:";
    /// <summary>Serialisierungsregeln für die unveränderlichen Providerdaten.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    /// <summary>Liest den unveränderlichen Ursprung.</summary>
    public static ScmEventObservation Observation(ScmIncomingEvent item)
        => JsonSerializer.Deserialize<ScmEventObservation>(item.ObservationJson, JsonOptions)!;
    /// <summary>Deterministische ID einer Hostaktion.</summary>
    public static Guid ActionId(Guid eventId, string purpose)
        => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{eventId:D}:{purpose}")).AsSpan(0, 16));
    /// <summary>Wiederholungsverzögerung mit beschränktem Jitter.</summary>
    public static long RetryAt(int failures, long now, DateTimeOffset? retryAfter = null)
        => retryAfter?.ToUnixTimeMilliseconds() ?? now + (failures switch { <= 1 => 30_000L, 2 => 120_000L, 3 => 600_000L, _ => 1_800_000L }) + Random.Shared.Next(0, 3000);

    /// <summary>Speichert eine vollständig gelesene Quelle und ihren Watermark gemeinsam.</summary>
    /// <param name="workItemId">Die eindeutig zugeordnete Aufgabe oder <see langword="null"/> für unzugeordnete Quellen.</param>
    /// <param name="sourceKey">Der Checkpoint-Schlüssel der Quelle.</param>
    /// <param name="batch">Der gelesene Batch samt Anfrage-Metadaten.</param>
    /// <param name="unassigned">Kennzeichnet, ob die Quelle keiner lokalen Aufgabe zugeordnet ist.</param>
    /// <param name="triggerKeyword">Das aktuell konfigurierte Trigger-Keyword für die
    /// Ereignisvalidierung; leere Werte fallen auf den Standard zurück.</param>
    /// <param name="delayKeyword">Das aktuell konfigurierte Verzögerungs-Keyword für die
    /// Direktivenauswertung; leere Werte fallen auf den Standard zurück.</param>
    /// <param name="unassignedRejection">Optionaler fachlicher Ablehnungsprüfer für Beobachtungen
    /// ohne Aufgabenzuordnung (assign-ausgelöste Batches): bei <paramref name="unassigned"/>
    /// ersetzt je Beobachtung deren eigene nicht-leere Ablehnung die pauschale
    /// <see cref="UnassignedDiagnostic"/> am jeweiligen Snapshot; die erste nicht-leere
    /// Ablehnung des Batches wird zusätzlich als
    /// <see cref="InboxDiscardDiagnosticPrefix"/>-präfixierte Diagnose auf den Quellen-Checkpoint
    /// gehoben; bei mehrdeutiger Zuordnung bleibt <see cref="AmbiguousAssignmentDiagnostic"/>
    /// führend.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public Task AcceptBatchAsync(Guid? workItemId, string sourceKey, ScmEventBatch batch,
        bool unassigned = false, string? triggerKeyword = null, string? delayKeyword = null,
        Func<ScmEventObservation, string?>? unassignedRejection = null, CancellationToken ct = default)
        => AcceptBatchCoreAsync(workItemId, sourceKey, batch, unassigned, triggerKeyword, delayKeyword,
            unassignedRejection, updateCheckpoint: true, ct);

    /// <summary>Nimmt eine einzelne serverseitig gepufferte, bereits generisch transformierte
    /// Beobachtung in denselben Ereigniskern auf. Im Gegensatz zum Pull-Eingang wird kein
    /// Quellen-Checkpoint/Watermark geschrieben: Der Auftrag ist bereits ein einzelnes Ereignis
    /// und nicht die vollständig gelesene Remote-Quelle.</summary>
    /// <param name="workItemId">Die aufgelöste lokale Aufgabe oder <see langword="null"/>.</param>
    /// <param name="observation">Die generische Beobachtung; keine provider-spezifische Payload.</param>
    /// <param name="unassigned">Kennzeichnet eine nicht zuordenbare Referenz.</param>
    /// <param name="triggerKeyword">Das konfigurierte Trigger-Keyword.</param>
    /// <param name="delayKeyword">Das konfigurierte Verzögerungs-Keyword.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Die Id des vorhandenen oder neu aufgenommenen Kernereignisses; <see langword="null"/>,
    /// wenn Validierung/Zuordnung die Beobachtung ohne Ereignis verworfen haben.</returns>
    public async Task<Guid?> AcceptPushedObservationAsync(Guid? workItemId, ScmEventObservation observation,
        bool unassigned = false, string? triggerKeyword = null, string? delayKeyword = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var batch = new ScmEventBatch(
            new ScmEventReadRequest(observation.Reference, observation.ContentKind, null, time.GetUtcNow()),
            [observation]);
        // Der sourceKey ist ohne Checkpoint nur Parametervertrag der gemeinsamen Aufnahme.
        // Die inhaltliche Dedup- und Snapshot-Identität entsteht ausschließlich aus den
        // pull-konsistenten ContentKey-/EventKey-Feldern der Beobachtung.
        try
        {
            await AcceptBatchCoreAsync(workItemId, "scm-work-order", batch, unassigned,
                triggerKeyword, delayKeyword, unassignedRejection: null, updateCheckpoint: false, ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // Koexistenz-Rennlauf (Schritt 9): Ein paralleler Eingangsweg hat denselben EventKey
            // zeitgleich aufgenommen; der eindeutige Index ist die authoritative Grenze der
            // „zuerst gewinnt"-Regel. Nur wenn das Ereignis tatsächlich (vom Gewinner) vorhanden
            // ist, gilt die Aufnahme als dedupliziert — jede andere Verletzung bleibt ein Fehler.
            // Die gescheiterte Aufnahme hinterlässt keine vergifteten Nachverfolgungsreste im
            // zyklusweit geteilten Kontext (die Aufnahme ist je Beobachtung eine abgeschlossene
            // Arbeitseinheit — ausstehende Fremdänderungen existieren hier nicht).
            db.ChangeTracker.Clear();
            var existing = await db.ScmIncomingEvents.AsNoTracking()
                .Where(x => x.EventKey == observation.EventKey)
                .Select(x => (Guid?)x.Id)
                .FirstOrDefaultAsync(ct);
            if (existing is not null)
                return existing;
            throw;
        }
        return await db.ScmIncomingEvents.AsNoTracking()
            .Where(x => x.EventKey == observation.EventKey)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            // SQLITE_CONSTRAINT (primärer Fehlercode 19) deckt Unique-/PK-Verletzungen ab;
            // die fachliche Prüfung, ob der eigene EventKey tatsächlich vorhanden ist,
            // erfolgt anschließend am Aufruferstandort.
            if (current is Microsoft.Data.Sqlite.SqliteException sqlite
                && sqlite.SqliteErrorCode == 19)
                return true;
        }
        return false;
    }

    private async Task AcceptBatchCoreAsync(Guid? workItemId, string sourceKey, ScmEventBatch batch,
        bool unassigned, string? triggerKeyword, string? delayKeyword,
        Func<ScmEventObservation, string?>? unassignedRejection, bool updateCheckpoint, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        ScmObservationCheckpoint? checkpoint = null;
        var visibleChange = false;
        if (updateCheckpoint)
        {
            checkpoint = await db.ScmObservationCheckpoints.FindAsync([sourceKey], ct);
            visibleChange = checkpoint?.Diagnostic is not null;
            if (checkpoint is null)
            {
                checkpoint = new ScmObservationCheckpoint { SourceKey = sourceKey };
                db.Add(checkpoint);
            }
        }
        var reference = batch.Request.Reference;
        var contentPrefix = string.Join('/', new[] { reference.Repository.ProviderPrefix.ToLowerInvariant(),
            reference.Repository.Host.ToLowerInvariant(), reference.Repository.RepositoryId, reference.Kind.ToString(),
            reference.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), batch.Request.ContentKind.ToString() }
            .Select(Uri.EscapeDataString)) + "/";
        var sourceSnapshots = await db.ScmContentSnapshots.Where(x => x.ContentKey.StartsWith(contentPrefix)).ToListAsync(ct);
        var unassignedDiagnostic = unassigned ? UnassignedDiagnostic : AmbiguousAssignmentDiagnostic;
        var pauseSet = false;
        string? firstRejection = null;
        foreach (var observation in batch.Observations.OrderBy(x => x.Revision).ThenBy(x => x.EventKey, StringComparer.Ordinal))
        {
            var snapshot = await db.ScmContentSnapshots.FindAsync([observation.ContentKey], ct);
            var concreteRejection = workItemId is null && unassigned ? unassignedRejection?.Invoke(observation) : null;
            firstRejection ??= concreteRejection;
            var rejection = workItemId is null
                ? unassigned ? concreteRejection ?? unassignedDiagnostic : unassignedDiagnostic
                : ScmEventValidationService.GetRejection(observation, triggerKeyword);
            var resolved = workItemId is not null && rejection != "Bearbeiter nicht bestimmbar";
            if (snapshot is not null && snapshot.BodyHash == observation.BodyHash && snapshot.IdentityResolved
                && snapshot.Diagnostic != AmbiguousAssignmentDiagnostic && snapshot.Diagnostic != UnassignedDiagnostic)
                continue;
            if (snapshot is null)
            {
                snapshot = new ScmContentSnapshot { ContentKey = observation.ContentKey };
                db.Add(snapshot);
                sourceSnapshots.Add(snapshot);
            }
            snapshot.BodyHash = observation.BodyHash;
            snapshot.Revision = observation.Revision.ToString("O");
            snapshot.IdentityResolved = resolved;
            snapshot.Diagnostic = rejection;
            if (rejection is not null || await db.ScmIncomingEvents.AnyAsync(x => x.EventKey == observation.EventKey, ct))
                continue;
            var item = new ScmIncomingEvent
            {
                WorkItemId = workItemId!.Value,
                EventKey = observation.EventKey,
                ObservationJson = JsonSerializer.Serialize(observation, JsonOptions),
                ReceivedUtc = time.GetUtcNow().ToUnixTimeMilliseconds()
            };
            var delay = ScmDelayDirective.Parse(observation.Body, delayKeyword, time.GetLocalNow());
            if (delay.Kind is ScmDelayDirective.ResultKind.Deferred)
            {
                // Die Zustellung ruht persistiert bis zum Zielzeitpunkt; der Empfangskommentar
                // wird über die Outbox beim nächsten Poll versendet, ohne die Zustellung auszulösen.
                item.Status = ScmIncomingEventStatus.Verzögert;
                item.NextAttemptUtc = delay.TargetUtc.ToUnixTimeMilliseconds();
                item.Reason = $"Verzögerte Ausführung bis {delay.TargetUtc.ToLocalTime():g} ('{delay.Argument}').";
                EnqueueDelayComment(item, observation,
                    $"Die Anfrage wurde empfangen und wird verzögert bis {delay.TargetUtc.ToLocalTime():g} verarbeitet.");
                pauseSet |= await PauseForDelayAsync(workItemId.Value, delay.TargetUtc, ct);
            }
            else if (delay.Kind is ScmDelayDirective.ResultKind.Invalid)
            {
                EnqueueDelayComment(item, observation,
                    $"Die Verzögerungsangabe wurde ignoriert: {delay.Reason} Die Anfrage wird regulär verarbeitet.");
            }
            db.Add(item);
            visibleChange = true;
        }
        if (checkpoint is not null)
        {
            checkpoint.WatermarkUtc = batch.Request.WatermarkUtc.ToUnixTimeMilliseconds();
            checkpoint.Failures = 0;
            checkpoint.NextAttemptUtc = null;
            checkpoint.ErrorCode = null;
            // Assign-Ablehnungen werden zusätzlich als Inbox:-Diagnose auf den Quellen-Checkpoint
            // gehoben: die Snapshot-Diagnose allein hätte keine Sichtbarkeit in den
            // Integrationshinweisen. Ein leerer Batch trägt keine verwertbare Beschreibung
            // (Textstand nach dem Watermark — eine remote nicht lesbare Beschreibung wird
            // pluginseitig zum Permanent-Fehler, nicht zum leeren Batch); ohne konkrete
            // Ablehnung bleibt die Unzugeordnet-Diagnose. Mehrdeutigkeit bleibt führend.
            checkpoint.Diagnostic = workItemId is null
                ? unassigned && unassignedRejection is not null
                    ? InboxDiscardDiagnosticPrefix + " " + (firstRejection ?? (batch.Observations.Count == 0
                        ? EmptyDescriptionBatchDiagnostic : UnassignedDiagnostic))
                    : unassignedDiagnostic
                : sourceSnapshots.Any(x => x.Diagnostic == AmbiguousAssignmentDiagnostic) ? AmbiguousAssignmentDiagnostic
                : sourceSnapshots.Any(x => x.Diagnostic == UnassignedDiagnostic) ? UnassignedDiagnostic : null;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (visibleChange || checkpoint?.Diagnostic is not null) notifier.Notify();
        // Pausen-Setzpfad der SCM-Startprüfung: erst nach dem Commit auslösen, damit die
        // Prüfung den persistierten Pausenzustand sieht.
        if (pauseSet) startCheckTrigger?.RequestStartCheck();
    }

    /// <summary>Legt den Empfangskommentar einer verzögerten oder verworfenen Direktive als
    /// wartende Hostaktion an. Die deterministische Aktions-ID verhindert doppelte Kommentare.</summary>
    private void EnqueueDelayComment(ScmIncomingEvent item, ScmEventObservation observation, string body)
    {
        var actionId = ActionId(item.Id, "waiting");
        db.Add(new ScmOutgoingAction
        {
            Id = actionId,
            EventId = item.Id,
            Purpose = "waiting",
            RequestJson = JsonSerializer.Serialize(new ScmResponseRequest(observation.Reference,
                actionId.ToString("D"), ScmResponseKind.Comment,
                Body: $"{body}\n<!-- softwareschmiede:event:{item.Id:D}:waiting -->"), JsonOptions)
        });
    }

    /// <summary>Pausiert die Aufgabe bis zum Direktiven-Zielzeitpunkt (Semantik von
    /// <see cref="WorkItemService.SetPauseAsync"/>: nur startbare Stati, niemals verkürzend).</summary>
    /// <returns><see langword="true"/>, wenn die Pause tatsächlich (neu) gesetzt wurde.</returns>
    private async Task<bool> PauseForDelayAsync(Guid workItemId, DateTimeOffset untilUtc, CancellationToken ct)
    {
        var task = await db.WorkItems.FindAsync([workItemId], ct);
        if (task is null || task.Status is not (WorkItemStatus.New or WorkItemStatus.Started or WorkItemStatus.Waiting)
            || task.PausedUntilUtc >= untilUtc)
            return false;
        task.PausedUntilUtc = untilUtc;
        db.LogEntries.Add(new LogEntry
        {
            Id = Guid.NewGuid(),
            WorkItemId = workItemId,
            Type = LogEntryType.SystemMessage,
            Content = $"Aufgabe pausiert bis {untilUtc:O} (verzögerte SCM-Ausführung).",
            Timestamp = time.GetUtcNow()
        });
        return true;
    }

    /// <summary>Beansprucht eine Aufgabe atomar für einen Prozess.</summary>
    public async Task<bool> ClaimTaskAsync(Guid taskId, string owner, CancellationToken ct)
    {
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var until = now + 60_000;
        var changed = await db.Database.ExecuteSqlAsync($"INSERT INTO ScmTaskLeases (AufgabeId, Owner, ExpiresUtc) VALUES ({taskId}, {owner}, {until}) ON CONFLICT(AufgabeId) DO UPDATE SET Owner = {owner}, ExpiresUtc = {until} WHERE ExpiresUtc < {now} OR Owner = {owner}", ct);
        return changed == 1;
    }
    /// <summary>Verlängert ausschließlich die eigene Lease.</summary>
    public Task<int> RenewTaskAsync(Guid taskId, string owner, CancellationToken ct)
        => db.ScmTaskLeases.Where(x => x.WorkItemId == taskId && x.Owner == owner)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiresUtc, time.GetUtcNow().ToUnixTimeMilliseconds() + 60_000), ct);
    /// <summary>Gibt ausschließlich die eigene Lease frei.</summary>
    public Task<int> ReleaseTaskAsync(Guid taskId, string owner, CancellationToken ct)
        => db.ScmTaskLeases.Where(x => x.WorkItemId == taskId && x.Owner == owner).ExecuteDeleteAsync(ct);

    /// <summary>Liefert die Ids der übergebenen Aufgaben mit mindestens einem Ereignis,
    /// das nur durch Benutzereingriff weitergeht: terminal klärbare Klärungsstati
    /// (<see cref="ScmIncomingEventStatus.NeedsManualClarification"/>) oder Hard-Stop
    /// <see cref="ScmIncomingEventStatus.Wartend"/> mit
    /// <see cref="ScmIncomingEvent.NextAttemptUtc"/> = <see cref="long.MaxValue"/>.</summary>
    /// <param name="workItemIds">Kandidatenmenge (typisch die geladenen aktiven Aufgaben).</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Menge der klärungsbedürftigen Aufgaben-Ids; leer bei leerer Eingabe ohne DB-Zugriff.</returns>
    public async Task<IReadOnlySet<Guid>> GetWorkItemIdsNeedingClarificationAsync(
        IEnumerable<Guid> workItemIds,
        CancellationToken ct = default)
    {
        var ids = workItemIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new HashSet<Guid>();

        var result = await db.ScmIncomingEvents
            .AsNoTracking()
            .Where(x => ids.Contains(x.WorkItemId)
                && (ScmIncomingEventStatus.NeedsManualClarification.Contains(x.Status)
                    || (x.Status == ScmIncomingEventStatus.Wartend && x.NextAttemptUtc == long.MaxValue)))
            .Select(x => x.WorkItemId)
            .Distinct()
            .ToListAsync(ct);
        return result.ToHashSet();
    }
}
