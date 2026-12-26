using Microsoft.EntityFrameworkCore;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.Application.Services;

/// <summary>Nimmt endanwenderseitige Zwischenprompts durable in die FIFO-Warteschlange einer
/// bereits bestehenden projektbezogenen Orchestrierungs-Session auf. Die Zustellung erfolgt
/// ausschließlich asynchron durch den Session-Host und respektiert dort Turn-Ende sowie Pause.</summary>
public sealed class ProjectOrchestrationUserPromptService(
    SoftwareschmiedeDbContext db,
    AppSettingService settings,
    ProjectOrchestrationSessionManager sessionManager)
{
    /// <summary>Reiht einen Zwischenprompt durable ein. Übergroße Eingaben werden über die
    /// zentrale 64-KiB-Validierung abgelehnt, niemals trunkiert. Ohne bestehende aktive
    /// Orchestrierungs-Session oder im kontrollierten Abschluss wird ebenfalls abgelehnt,
    /// damit keine unzustellbare Benutzeranweisung als Warteschlangenrest entsteht.</summary>
    public async Task<ProjectOrchestrationUserPrompt> EnqueueAsync(Guid projectId, string promptText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(promptText))
            throw new InvalidOperationException("Der Zwischenprompt darf nicht leer sein. Er wurde nicht gespeichert.");
        OrchestrationPromptValidator.Validate(promptText);
        if (await settings.GetScmProcessingModeAsync(ct).ConfigureAwait(false) != ScmProcessingMode.SmartOrchestration)
            throw new InvalidOperationException("Zwischenprompts sind nur im aktiven smarten Orchestrierungsmodus zulässig.");

        var project = await db.Projects.FindAsync([projectId], ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Projekt {projectId} nicht gefunden.");
        if (project.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing)
            throw new InvalidOperationException("Die Orchestrierungs-Session befindet sich im kontrollierten Abschluss. Neue Zwischenprompts werden nicht mehr angenommen.");
        if (sessionManager.GetQuarantine(projectId) is not null)
        {
            // In Quarantäne wird jeder Hoststart fail-closed verweigert: Es gibt keinen laufenden
            // Turn und niemanden, der den Prompt zustellen könnte. Die durable Annahme mit einer
            // falschen Zustellzusage wäre ein unzustellbarer Warteschlangenrest.
            throw new InvalidOperationException("Dieses Projekt ist vorübergehend von der Orchestrierung ausgeschlossen (Quarantäne), weil der Nachweis der vollständigen Beendigung einer früheren Session noch aussteht. Zwischenprompts können erst nach der automatischen Aufhebung der Quarantäne wieder angenommen werden. Der Zwischenprompt wurde nicht gespeichert.");
        }
        if (string.IsNullOrWhiteSpace(project.OrchestrationSessionId) && sessionManager.GetRuntimeSnapshot(projectId) is null)
            throw new InvalidOperationException("Für dieses Projekt besteht aktuell keine aktive Orchestrierungs-Session. Der Zwischenprompt wurde nicht gespeichert.");

        var prompt = new ProjectOrchestrationUserPrompt
        {
            ProjectId = projectId,
            PromptText = promptText.Trim(),
            Status = ProjectOrchestrationUserPromptStatus.Pending,
            CreatedUtc = DateTimeOffset.UtcNow,
        };
        db.ProjectOrchestrationUserPrompts.Add(prompt);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        // Die durable Aufnahme ist der fachliche Commit-Point. Danach wird der Host nur geweckt;
        // selbst ein verpasster Weckruf wäre durch die Wiederherstellung nach Neustart heilbar.
        await sessionManager.NotifyUserPromptEnqueuedAsync(projectId, ct).ConfigureAwait(false);
        return prompt;
    }

    /// <summary>Listet rein lesend die für die Warteschlangenansicht relevanten Zwischenprompts:
    /// wartende, aktuell zugestellte und endgültig fehlerhafte Einträge in FIFO-Reihenfolge.
    /// Bereits zugestellte Aufnahmen werden vor der Begrenzung ausgeschlossen, damit ein langer
    /// Verlauf niemals einen aktuell wartenden Prompt aus der sichtbaren Warteschlange verdrängt.</summary>
    public async Task<IReadOnlyList<ProjectOrchestrationUserPrompt>> ListQueueVisibleAsync(
        Guid projectId, int maxCount = 100, CancellationToken ct = default)
        => await db.ProjectOrchestrationUserPrompts.AsNoTracking()
            .Where(x => x.ProjectId == projectId
                && x.Status != ProjectOrchestrationUserPromptStatus.Completed)
            .OrderBy(x => x.CreatedUtc)
            .ThenBy(x => x.Id)
            .Take(maxCount)
            .ToListAsync(ct);

    /// <summary>Löscht einen noch wartenden Zwischenprompt durable und atomar. Die Statusbedingung
    /// ist Teil desselben Löschbefehls: Beginnt der sequenzierte Host die Zustellung zuerst, ist der
    /// Eintrag bereits <see cref="ProjectOrchestrationUserPromptStatus.Processing"/> und die Methode
    /// liefert ehrlich <see langword="false"/> statt eine nachträgliche Zustellung zu verbergen.
    /// Wird umgekehrt zuerst gelöscht, fehlt der Datensatz dem Host bereits vor dessen
    /// Zustellungsbeginn.</summary>
    /// <returns><see langword="true"/>, wenn genau dieser noch wartende Projektprompt gelöscht wurde;
    /// andernfalls <see langword="false"/>.</returns>
    public async Task<bool> DeletePendingAsync(Guid projectId, Guid promptId, CancellationToken ct = default)
    {
        var deleted = await db.ProjectOrchestrationUserPrompts
            .Where(x => x.ProjectId == projectId
                && x.Id == promptId
                && x.Status == ProjectOrchestrationUserPromptStatus.Pending)
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);
        return deleted == 1;
    }
}
