namespace Softwareschmiede.Application.Services;

/// <summary>Zentrale fachliche Aufzeichnung erfolgreicher Prompt-Übergaben als Aufgabenaktivität.
/// Implementierungen werden ausschließlich von den fachlichen Prompt-Aufrufschichten aufgerufen,
/// nachdem deren <c>CliPromptSubmission.Handover</c> erfolgreich abgeschlossen wurde. Technische
/// Session-Ereignisse, Zugriffsproben, SCM-Steuerinteraktionen und direkte Konsolen-Tastatureingaben
/// erhalten keinen Aufrufpfad zu dieser Schnittstelle.</summary>
public interface IWorkItemActivityRecorder
{
    /// <summary>Zeichnet die soeben bestätigte Übergabe eines fachlichen Prompts für eine Aufgabe auf.
    /// Der Zeitpunkt wird von der Implementierung unmittelbar beim Aufruf bestimmt und atomar monoton
    /// persistiert; ein bereits bekannter neuerer Wert bleibt erhalten.</summary>
    /// <param name="workItemId">ID der Aufgabe, deren Agentensitzung den Prompt bestätigt übernommen hat.</param>
    /// <returns>Ein Task, der nach abgeschlossener Persistenz endet. Da die Übergabe zum Aufrufzeitpunkt
    /// bereits bestätigt und fachlich unumkehrbar ist, wird die Aufzeichnung nicht an ein aufruferspezifisches
    /// Abbruchtoken gekoppelt. Implementierungen müssen Persistenzfehler intern protokollieren und dürfen
    /// sie nicht an den Aufrufer weitergeben, damit eine bestätigte Zustellung niemals nachträglich als
    /// fehlgeschlagen erscheint oder versehentlich erneut zugestellt wird.</returns>
    Task RecordPromptHandoverAsync(Guid workItemId);
}
