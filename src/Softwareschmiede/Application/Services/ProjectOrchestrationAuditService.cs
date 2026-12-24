using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Schreibt und liest projektbezogene Audit-Einträge der Orchestrierung. Die Einträge
/// korrelieren kontrollierte Orchestrierungsaktionen batchbezogen (Kausalität über den zum
/// Aufrufzeitpunkt offenen Zustell-Batch) und enthalten niemals Geheimnisse — Parameter werden
/// ausschließlich redigiert übergeben. Die normalisierte Repository-Korrelation ist Pflichtfeld.</summary>
public sealed class ProjectOrchestrationAuditService(SoftwareschmiedeDbContext db, ILogger<ProjectOrchestrationAuditService> logger)
{
    /// <summary>Zeichnet einen Audit-Eintrag auf.</summary>
    /// <param name="entry">Der aufzuzeichnende Eintrag. Pflichtfelder: <c>ProjectId</c>,
    /// <c>CanonicalRepositoryAddress</c> (normalisierte Repository-Korrelation), <c>ToolName</c>,
    /// <c>Outcome</c>, <c>CorrelationId</c>.</param>
    /// <param name="ct">Abbruchtoken.</param>
    public async Task<ProjectOrchestrationAuditEntry> RecordAsync(ProjectOrchestrationAuditEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.ProjectId == Guid.Empty)
            throw new InvalidOperationException("Der Audit-Eintrag erfordert eine Projekt-Zuordnung.");
        if (string.IsNullOrWhiteSpace(entry.CanonicalRepositoryAddress))
            throw new InvalidOperationException("Der Audit-Eintrag erfordert die normalisierte Repository-Korrelation (kanonischer Schlüssel).");
        if (string.IsNullOrWhiteSpace(entry.ToolName))
            throw new InvalidOperationException("Der Audit-Eintrag erfordert den Werkzeugnamen.");
        if (string.IsNullOrWhiteSpace(entry.Outcome))
            throw new InvalidOperationException("Der Audit-Eintrag erfordert ein Ergebnis.");
        if (string.IsNullOrWhiteSpace(entry.CorrelationId))
            throw new InvalidOperationException("Der Audit-Eintrag erfordert eine technische Korrelations-ID.");
        OrchestrationPromptValidator.ValidateIdentifier(entry.RequestId, nameof(entry.RequestId));
        OrchestrationPromptValidator.ValidateIdentifier(entry.SessionId, nameof(entry.SessionId));
        OrchestrationPromptValidator.ValidateIdentifier(entry.CliRunId, nameof(entry.CliRunId));
        OrchestrationPromptValidator.ValidateIdentifier(entry.ConfirmationId, nameof(entry.ConfirmationId));
        OrchestrationPromptValidator.ValidateIdentifier(entry.CorrelationId, nameof(entry.CorrelationId));

        if (entry.Id == Guid.Empty)
        {
            entry.Id = Guid.NewGuid();
        }

        if (entry.TimestampUtc == default)
        {
            entry.TimestampUtc = DateTimeOffset.UtcNow;
        }

        db.ProjectOrchestrationAuditEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        logger.LogDebug("Orchestrierungs-Audit-Eintrag {EintragId} für Projekt {ProjektId}, Werkzeug {Werkzeug} aufgezeichnet.",
            entry.Id, entry.ProjectId, entry.ToolName);
        return entry;
    }

    /// <summary>Listet die Audit-Einträge eines Projekts, neueste zuerst.</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationAuditEntry>> ListByProjectAsync(
        Guid projectId, int maxCount = 200, CancellationToken ct = default)
        => await db.ProjectOrchestrationAuditEntries.AsNoTracking()
            .Where(x => x.ProjectId == projectId)
            .OrderByDescending(x => x.TimestampUtc)
            .Take(maxCount)
            .ToListAsync(ct);

    /// <summary>Listet die Audit-Einträge eines Zustell-Batches (batchbezogene Kausalität).</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationAuditEntry>> ListByBatchAsync(
        Guid batchId, CancellationToken ct = default)
        => await db.ProjectOrchestrationAuditEntries.AsNoTracking()
            .Where(x => x.BatchId == batchId)
            .OrderBy(x => x.TimestampUtc)
            .ToListAsync(ct);
}
