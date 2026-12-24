using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure;

namespace Softwareschmiede.Application.Services;

/// <summary>Schmaler Ausführungsadapter für die MCP-Werkzeuge. Er kapselt die bestehenden
/// manuellen Start-, Stopp-, Abschluss-, Prompt- und Live-Status-Pfade, ohne deren
/// Serialisierungs- oder Fachsemantik zu duplizieren.</summary>
public interface IOrchestrationExecutionGateway
{
    /// <summary>Liefert, ob aktuell ein CLI-Prozess der Aufgabe läuft.</summary>
    bool IsRunning(Guid workItemId);

    /// <summary>Liefert den aktuellen Live-Run-Status oder <see langword="null"/>.</summary>
    WorkItemRunStatus? GetLiveRunStatus(Guid workItemId);

    /// <summary>Liefert den aktuell geplanten Prompt oder <see langword="null"/>.</summary>
    ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId);

    /// <summary>Startet den vollständigen Prozess bzw. reaktiviert die CLI über die bestehenden koordinierten Services.</summary>
    Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct);

    /// <summary>Beendet eine laufende CLI über den bestehenden idempotenten Servicepfad.</summary>
    Task StopCliAsync(Guid workItemId, CancellationToken ct);

    /// <summary>Beendet eine Aufgabe über denselben Geschäftsvorgang wie die manuelle UI.</summary>
    Task CompleteAsync(Guid workItemId, CancellationToken ct);

    /// <summary>Sendet einen Prompt unmittelbar an die aktive Session; <see langword="true"/>, sobald die
    /// Transportübergabe bestätigt ist (auch wenn der Turn danach noch läuft oder später fehlschlägt);
    /// <see langword="false"/> bei fehlender/verweigerter/nicht bestätigter Zustellung — einschließlich der
    /// vertragsseitigen Ablehnung bei einem in-flight ACP-Turn.</summary>
    Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct);
}

/// <summary>Fachlicher Konfigurationsfehler der automatischen CLI-Auswahl. Im Gegensatz zu einem
/// bereits laufenden oder sonstwie ungültigen Arbeitszustand darf ein orchestrierter Start hier niemals
/// auf ein beliebiges Ersatzplugin ausweichen.</summary>
public sealed class PluginConfigurationException(string message, IReadOnlyList<string> ignoredPluginPrefixes)
    : InvalidOperationException(message)
{
    /// <summary>Konfigurierte, aber nicht ausführbare Plugin-Zuordnungen aus der Fallbackkette.</summary>
    public IReadOnlyList<string> IgnoredPluginPrefixes { get; } = ignoredPluginPrefixes;
}

/// <summary>Ausführungsnaht für den tatsächlichen Prozessstart nach der bereits erfolgten,
/// aktivierungsbewussten Plugin-Auflösung.</summary>
public interface IOrchestratedWorkItemStarter
{
    /// <summary>Startet den Erststart oder den Neustart im vorhandenen Klon mit genau dem aufgelösten Plugin.</summary>
    Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, string aiPluginPrefix, CancellationToken ct);
}

/// <summary>Produktive Startnaht. Beide Startpfade bleiben strict, damit auch ein spätes
/// Plugin-Versagen niemals ein Ersatzplugin wählt.</summary>
public sealed class StrictOrchestratedWorkItemStarter(DevelopmentProcessService developmentProcess) : IOrchestratedWorkItemStarter
{
    /// <inheritdoc/>
    public async Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, string aiPluginPrefix, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(workItem.LocalClonePath))
        {
            await developmentProcess.StartProcessAndCliAsync(
                workItem.Id,
                repository.RepositoryUrl,
                repository.DefaultSourceBranchName ?? workItem.BaseBranchName,
                aiPluginPrefix,
                ct,
                strictPluginSelection: true);
            return;
        }

        await developmentProcess.RestartCliAsync(workItem.Id, aiPluginPrefix, null, ct, strictPluginSelection: true);
    }
}

/// <summary>Produktiver Ausführungsadapter auf Basis der bestehenden manuellen Services.</summary>
public sealed class OrchestrationExecutionGateway(
    DevelopmentProcessService developmentProcess,
    AiExecutionService aiExecution,
    PromptScheduleDispatchService promptDispatch,
    PluginSelectionService pluginSelection,
    IOrchestratedWorkItemStarter workItemStarter,
    IWorkItemActivityRecorder? activityRecorder = null) : IOrchestrationExecutionGateway
{
    /// <inheritdoc/>
    public bool IsRunning(Guid workItemId) => aiExecution.IsRunning(workItemId);

    /// <inheritdoc/>
    public WorkItemRunStatus? GetLiveRunStatus(Guid workItemId) => aiExecution.GetLiveRunStatus(workItemId);

    /// <inheritdoc/>
    public ScheduledPromptInfo? GetScheduledPromptStatus(Guid workItemId) => promptDispatch.GetScheduledPromptStatus(workItemId);

    /// <inheritdoc/>
    public async Task StartOrRestartAsync(WorkItem workItem, GitRepository repository, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        ArgumentNullException.ThrowIfNull(repository);
        var resolution = await pluginSelection.ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync(
            workItem.AiPluginPrefix,
            workItem.ProjectId,
            ct);
        if (resolution.PluginPrefix is null)
        {
            var chain = resolution.IgnoredPluginPrefixes.Count == 0
                ? "Es ist überhaupt keine Plugin-Zuordnung konfiguriert."
                : $"Ignorierte, nicht ausführbare Zuordnungen: {string.Join(", ", resolution.IgnoredPluginPrefixes)}.";
            throw new PluginConfigurationException(
                "Keine ausführbare Entwicklungs-CLI konfiguriert. Die Kette Aufgaben-Plugin → Projekt-Default → " +
                $"globaler Default → Standard-CLI enthält kein installiertes und aktiviertes Plugin. {chain} " +
                "Starten Sie die Aufgabe nicht erneut, sondern weisen Sie den Anwender darauf hin, in den Einstellungen " +
                "der Softwareschmiede-App eines der genannten Plugins zu aktivieren bzw. einzurichten oder die Plugin-Zuordnung der Aufgabe zu korrigieren.",
                resolution.IgnoredPluginPrefixes);
        }

        await workItemStarter.StartOrRestartAsync(workItem, repository, resolution.PluginPrefix, ct);
    }

    /// <inheritdoc/>
    public Task StopCliAsync(Guid workItemId, CancellationToken ct) => aiExecution.StopCliAsync(workItemId, ct);

    /// <inheritdoc/>
    public Task CompleteAsync(Guid workItemId, CancellationToken ct) => developmentProcess.CompleteAsync(workItemId, ct);

    /// <inheritdoc/>
    public async Task<bool> SendPromptAsync(Guid workItemId, string promptText, CancellationToken ct)
    {
        var session = aiExecution.GetCliSession(workItemId);
        if (session is null)
        {
            return false;
        }

        CliPromptSubmission submission;
        try
        {
            submission = session.WritePromptAsync(promptText, ct);
            // delivered ist verbindlich an die bestätigte Transportübergabe gebunden — nicht ans
            // Turn-Ende: Ein nach bestätigter Übergabe fehlschlagender Turn ändert das Ergebnis nicht.
            await submission.Handover.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Jeder Ausnahmefehler des Versands — fehlgeschlagener Schreibvorgang, verworfene Session
            // oder die vertragsseitige Busy-Ablehnung eines in-flight ACP-Turns — ist eine nicht
            // bestätigte Übergabe und darf niemals als Zustellung erscheinen.
            return false;
        }

        // Die Aktivitätsaufzeichnung steht außerhalb des Übergabe-Fehlerpfads: Ab hier ist die
        // Zustellung fachlich erfolgt, und ein Persistenzproblem darf delivered nicht nachträglich
        // auf false drehen (sonst entstünde eine gefährliche Doppelzustellung).
        if (activityRecorder is not null)
            await activityRecorder.RecordPromptHandoverAsync(workItemId);
        return true;
    }
}
