using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.ValueObjects;

namespace Softwareschmiede.App.Services;

/// <summary>Abstrahiert UI-Dialoge für das MVVM-Muster.</summary>
public interface IDialogService
{
    /// <summary>Zeigt eine Bestätigungsabfrage an und gibt zurück, ob der Benutzer bestätigt hat.</summary>
    bool ConfirmDialog(string message, string title);

    /// <summary>Zeigt die Drei-Wege-Abfrage zur Datenbankübernahme beim Pfadwechsel
    /// (Übernehmen / Frisch starten / Abbrechen). Fenster-Schließen entspricht Abbrechen.</summary>
    DatabaseCopyDecision ShowDatabaseCopyDecisionDialog(string message, string title);

    /// <summary>Öffnet den Repository-Zuweisungs-Dialog und gibt zurück, ob der Benutzer bestätigt hat.</summary>
    bool RepositoryAssignDialog(RepositoryAssignViewModel viewModel);

    /// <summary>Öffnet den Dialog zur Bearbeitung des Arbeitsverzeichnisses und gibt zurück, ob der Benutzer bestätigt hat.</summary>
    bool WorkingDirectoryEditDialog(WorkingDirectoryEditViewModel viewModel);

    /// <summary>Zeigt den Plugin-Auswahl-Dialog und gibt das Ergebnis der Benutzerauswahl zurück.</summary>
    Task<PluginSelectionResult> ShowPluginSelectionDialogAsync(
        IEnumerable<string> availablePlugins,
        string? currentSelection,
        CancellationToken ct = default);

    /// <summary>Zeigt den Issue-Auswahl-Dialog und gibt das gewählte Issue zurück, oder null wenn abgebrochen.</summary>
    Task<Issue?> ShowIssueSelectionDialogAsync(
        IssueSelectionDialogViewModel viewModel,
        CancellationToken ct = default);

    /// <summary>Zeigt den Issue-Anlage-Dialog und gibt das Ergebnis zurück, oder null wenn abgebrochen.</summary>
    Task<IssueCreateDialogResult?> ShowIssueCreateDialogAsync(
        IssueCreateDialogViewModel viewModel,
        CancellationToken ct = default);

    /// <summary>Zeigt die offenen To-Dos einer Aufgabe read-only an.</summary>
    Task ShowOpenTodosDialogAsync(
        OpenTodosDialogViewModel viewModel,
        CancellationToken ct = default);

    /// <summary>Zeigt die projektbezogene Orchestrierungs-Audit-Einsicht read-only an.</summary>
    Task ShowProjectOrchestrationAuditDialogAsync(
        ProjectOrchestrationAuditDialogViewModel viewModel,
        CancellationToken ct = default);

    /// <summary>Zeigt den Solution-Auswahl-Dialog und gibt den gewählten Solution-Pfad zurück, oder null wenn abgebrochen.</summary>
    Task<string?> ShowSolutionSelectionDialogAsync(
        IReadOnlyList<string> solutionPath,
        CancellationToken ct = default);

    /// <summary>Zeigt den Dialog zum Einstellen oder Aufheben einer Aufgaben-Pause und gibt das Ergebnis zurück, oder null wenn abgebrochen.</summary>
    Task<PauseWorkItemResult?> ShowWorkItemPauseDialogAsync(
        PauseWorkItemDialogViewModel viewModel,
        CancellationToken ct = default);

    /// <summary>Zeigt einen Speichern-Dialog und gibt den gewählten Dateipfad zurück, oder null wenn abgebrochen.</summary>
    Task<string?> ShowSaveFileDialogAsync(
        string title,
        string filter,
        string defaultFileName,
        string? initialDirectory = null,
        CancellationToken ct = default);

    /// <summary>Zeigt einen Öffnen-Dialog und gibt den gewählten Dateipfad zurück, oder null wenn abgebrochen.</summary>
    Task<string?> ShowOpenFileDialogAsync(
        string title,
        string filter,
        string? initialDirectory = null,
        CancellationToken ct = default);

    /// <summary>Zeigt das Konsolentestfenster für das CLI-Ausgabe-Replay nicht-modal an
    /// (kehrt nach dem Anzeigen zurück — das Fenster bleibt parallel zur Anwendung nutzbar).</summary>
    Task ShowConsoleTestDialogAsync(
        ConsoleTestViewModel viewModel,
        CancellationToken ct = default);

    /// <summary>Zeigt den geführten Wizard zur GitHub-App-Einrichtung modal an.</summary>
    /// <param name="viewModel">Das Wizard-ViewModel.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn die Anbindung erfolgreich übermittelt wurde; sonst <see langword="false"/>.</returns>
    Task<bool> ShowGitHubAppSetupWizardAsync(
        GitHubAppSetupWizardViewModel viewModel,
        CancellationToken ct = default);
}
