using Softwareschmiede.Domain.Terminal;

namespace Softwareschmiede.Infrastructure.Terminal;

/// <summary>Gemeinsame Abstraktion einer interaktiven Terminal-Session (PTY- oder Pipe-Backend):
/// kapselt Prozess, Ein-/Ausgabe-Streams, den gerenderten <see cref="TerminalBuffer"/> und den
/// Session-Lebenszyklus inklusive Exit-/Fehler-Ereignissen. Die modusübergreifenden Session-Member
/// erbt die Schnittstelle von <see cref="ICliSession"/>.</summary>
public interface ITerminalSession : ICliSession
{
    /// <summary>Schreibbarer Stream für Tastatureingaben an den Prozess.</summary>
    Stream InputStream { get; }

    /// <summary>Lesbarer Stream für die Prozessausgabe.</summary>
    Stream OutputStream { get; }

    /// <summary>Der Terminal-Buffer dieser Sitzung (wird von der Leseschleife befüllt).</summary>
    TerminalBuffer Buffer { get; }

    /// <summary>Gibt an, ob die Session über ein echtes Pseudo-Terminal (ConPTY) läuft.</summary>
    bool IsPseudoTerminal { get; }

    /// <summary>Gibt an, ob die Session-Geometrie zur Laufzeit geändert werden darf.
    /// <c>true</c>: ein anzeigendes Control darf <see cref="TerminalBuffer.Resize"/> auf dem
    /// <see cref="Buffer"/> aufrufen und Größenänderungen über <see cref="Resize"/> melden.
    /// <c>false</c> bei fixierter Geometrie (z. B. Wiedergabe einer Aufzeichnung): dann darf der
    /// Aufrufer weder <see cref="Resize"/> noch <see cref="TerminalBuffer.Resize"/> aufrufen.</summary>
    bool SupportsResize { get; }

    /// <summary>Schreibt bereits kodierte Eingabebytes serialisiert in den Input-Stream der Sitzung.</summary>
    Task WriteInputAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct = default);

    /// <summary>Ändert die Größe des Terminals/der Pseudo Console. Identische Aufrufe werden dedupliziert.</summary>
    bool Resize(int cols, int rows);

    /// <summary>Meldet eine Benutzereingabe an die Status-Erkennung.</summary>
    void MarkInputActivity();

    /// <summary>Meldet gelesene Ausgabe der CLI an die Status-Erkennung.</summary>
    void MarkOutputActivity();

    /// <summary>Wartet begrenzt darauf, dass die Leseschleife den Output-Stream bis zum Ende verarbeitet hat.</summary>
    Task<bool> DrainOutputAsync(TimeSpan timeout, CancellationToken ct = default);

    /// <summary>Baut den <see cref="Buffer"/> synchron aus den gespeicherten Replay-Chunks neu auf
    /// (für die Neuanbindung eines Terminal-Controls an eine laufende Session).</summary>
    void RebuildBufferFromReplay();

    /// <summary>Wird pro gelesenem Roh-Chunk ausgelöst (vor dem Parsen).</summary>
    event EventHandler<TerminalOutputChunkEventArgs>? OutputChunk;

    /// <summary>Wird nach jeder erfolgreichen Verarbeitung eines Ausgabe-Chunks durch die Leseschleife ausgelöst.</summary>
    event EventHandler? BufferChanged;
}
