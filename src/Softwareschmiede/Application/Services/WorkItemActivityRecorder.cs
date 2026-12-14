using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Softwareschmiede.Application.Services;

/// <summary>Produktiver, singleton-tauglicher <see cref="IWorkItemActivityRecorder"/> auf Basis
/// eines frischen DI-Scopes je Aufzeichnung. Jeder Aufruf nutzt dadurch einen eigenen DbContext;
/// die Monotonie entsteht nicht durch prozessinterne Serialisierung, sondern durch die atomare
/// Maximum-Aktualisierung in <see cref="WorkItemService.TryAdvanceLastActivityUtcAsync"/>.</summary>
public sealed class WorkItemActivityRecorder(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<WorkItemActivityRecorder> logger) : IWorkItemActivityRecorder
{
    /// <inheritdoc/>
    public async Task RecordPromptHandoverAsync(Guid workItemId)
    {
        // Die Zeit wird erst hier — nach dem erfolgreich abgeschlossenen Handover der Aufrufschicht —
        // genommen. Sie repräsentiert damit die bestätigte Übergabe, nicht Klick/Versuch und nicht
        // das spätere Turn-Ende. Auf Millisekunden wird in der Persistenzmechanik normiert.
        var handoverUtc = timeProvider.GetUtcNow();

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var workItems = scope.ServiceProvider.GetRequiredService<WorkItemService>();
            var advanced = await workItems.TryAdvanceLastActivityUtcAsync(workItemId, handoverUtc, CancellationToken.None);
            if (!advanced)
            {
                // Das ist im Normalfall eine verlorene, aber korrekte Race gegen einen neueren oder
                // gleichen Aktivitätswert. Ein fehlender Datensatz wird bewusst nicht zum Zustellfehler:
                // Die Übergabe selbst war bereits bestätigt und kann nicht mehr ungeschehen gemacht werden.
                logger.LogDebug(
                    "LastActivityUtc für Aufgabe {AufgabeId} wurde nicht vorgezogen; bereits gleicher/neuerer Wert oder Aufgabe nicht vorhanden.",
                    workItemId);
            }
        }
        catch (Exception ex)
        {
            // Persistenzfehler dürfen eine bereits bestätigte Zustellung nicht nachträglich in einen
            // Übergabefehler umdeuten (sonst entstünden Redelivery/Doppelzustellung oder falsches
            // ZustellungUngewiss). Sie werden sichtbar protokolliert; der monotone Schreibpfad selbst
            // bleibt für alle ordnungsgemäß funktionierenden Datenbankzustände verbindlich.
            logger.LogError(
                ex,
                "LastActivityUtc für Aufgabe {AufgabeId} konnte nach bestätigter Prompt-Übergabe nicht persistiert werden.",
                workItemId);
        }
    }
}
