using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.App.ViewModels;

/// <summary>ViewModel des Drei-Wege-Dialogs zur Datenbankübernahme beim Pfadwechsel.</summary>
public sealed class DatabaseCopyDecisionDialogViewModel
{
    /// <summary>Erstellt eine neue Instanz von <see cref="DatabaseCopyDecisionDialogViewModel"/>.</summary>
    /// <param name="message">Die im Dialog anzuzeigende Hinweisnachricht.</param>
    public DatabaseCopyDecisionDialogViewModel(string message)
    {
        Message = message;
    }

    /// <summary>Anzuzeigende Hinweisnachricht.</summary>
    public string Message { get; }

    /// <summary>Gewählte Entscheidung; bleibt <see cref="DatabaseCopyDecision.Cancel"/>, wenn das Fenster geschlossen wird.</summary>
    public DatabaseCopyDecision Decision { get; set; } = DatabaseCopyDecision.Cancel;
}
