using System.Diagnostics;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.Infrastructure;

/// <summary>Minimaler gemeinsamer Vertrag einer interaktiven CLI-Session einer Aufgabe —
/// unabhängig vom Hosting-Modus (Konsolen-Session über <see cref="ITerminalSession"/> oder
/// ACP-Session über <c>IAcpSession</c>). Trägt exakt die Member, die Session-Verwaltung,
/// Statusabbildung und Prompt-Zustellung modusübergreifend benötigen.</summary>
public interface ICliSession : IDisposable
{
    /// <summary>Der verwaltete Prozess der Sitzung.</summary>
    Process Process { get; }

    /// <summary>Laufzeitstatus der aktiven CLI innerhalb der Sitzung.</summary>
    CliRuntimeStatus RuntimeStatus { get; }

    /// <summary>Der Exit-Code des Prozesses nach dessen Beendigung, oder <c>null</c>.</summary>
    int? ExitCode { get; }

    /// <summary>Der erste fatale Laufzeitfehler der Session, oder <c>null</c>, solange kein Fehler
    /// aufgetreten ist. Wird gesetzt, <em>bevor</em> <see cref="Failed"/> ausgelöst wird, damit ein
    /// Fehler, der vor der Registrierung eines <see cref="Failed"/>-Handlers auftrat, nachträglich
    /// erkannt werden kann.</summary>
    TerminalSessionFailedEventArgs? Failure { get; }

    /// <summary>Übermittelt einen Prompt an die CLI der Session (modusabhängig:
    /// Tasten-Simulation im Konsolen-Modus, <c>session/prompt</c> im ACP-Modus).</summary>
    /// <returns>Ein dem einzelnen Aufruf zugeordnetes <see cref="CliPromptSubmission"/> mit getrennt
    /// beobachtbarer Übergabe- und Turn-Phase. Die Übergabe gilt als bestätigt, wenn
    /// <see cref="CliPromptSubmission.Handover"/> erfolgreich abschließt. Ausnahmen vor dem ersten
    /// Transportbyte (Validierung, verworfene Session, im ACP-Modus die Turn-Zulassungsablehnung bei
    /// einem in-flight Turn) werden synchron geworfen und bedeuten ebenfalls eine nicht bestätigte
    /// Übergabe. Das Abbruchtoken gilt nur für die Übergabephase.</returns>
    CliPromptSubmission WritePromptAsync(string prompt, CancellationToken ct);

    /// <summary>Wird bei Beendigung des Prozesses ausgelöst; trägt den Exit-Code, soweit ermittelbar.</summary>
    event EventHandler<TerminalSessionExitedEventArgs>? Exited;

    /// <summary>Wird bei einem fatalen Laufzeitfehler der Session ausgelöst.</summary>
    event EventHandler<TerminalSessionFailedEventArgs>? Failed;

    /// <summary>Wird ausgelöst, wenn sich der Laufzeitstatus der CLI ändert.</summary>
    event EventHandler<CliRuntimeStatusChangedEventArgs>? RuntimeStatusChanged;
}
