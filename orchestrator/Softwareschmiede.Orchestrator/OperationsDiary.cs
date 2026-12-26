using System.Text.Json;

namespace Softwareschmiede.Orchestrator;

/// <summary>
/// Betriebstagebuch des Orchestrators: append-only JSONL-Dateien mit Tagesrotation (UTC).
/// Die Dateien sind die durable Langzeitbelegquelle für den Probebetrieb — sie werden nie
/// überschrieben, nur angehängt, und jeder Eintrag wird sofort auf den Datenträger geflusht.
/// </summary>
public sealed class OperationsDiary : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new();

    private readonly object sync = new();
    private StreamWriter? writer;
    private DateOnly currentDateUtc;

    public OperationsDiary()
    {
        DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Softwareschmiede.Orchestrator",
            "diary");
        Directory.CreateDirectory(DirectoryPath);
    }

    /// <summary>Verzeichnis, in dem die Tagesdateien diary-yyyy-MM-dd.jsonl liegen.</summary>
    public string DirectoryPath { get; }

    /// <summary>Pfad der heutigen (UTC) Tagebuchdatei.</summary>
    public static string FilePathForDate(string directoryPath, DateOnly dateUtc)
        => Path.Combine(directoryPath, $"diary-{dateUtc:yyyy-MM-dd}.jsonl");

    /// <summary>
    /// Hängt einen Eintrag an das Tagebuch an und flusht sofort.
    /// Liefert false, wenn der Schreibzugriff fehlschlägt — der Fehler kann dann naturgemäß
    /// nicht selbst im Tagebuch belegt werden und muss vom Aufrufer anderweitig behandelt werden.
    /// </summary>
    public bool TryWrite(string level, string component, string eventName, object? data, out string? error)
    {
        lock (sync)
        {
            try
            {
                EnsureWriterForToday();
                var entry = new
                {
                    timestampUtc = DateTime.UtcNow,
                    level,
                    component,
                    @event = eventName,
                    data,
                };
                writer!.WriteLine(JsonSerializer.Serialize(entry, SerializerOptions));
                // AutoFlush leert nur den Writer-Puffer; Flush(true) stellt die Haltbarkeit
                // bis auf den Datenträger sicher (Langzeitbeleg auch bei Prozessabbruch).
                writer.Flush();
                if (writer.BaseStream is FileStream fileStream)
                {
                    fileStream.Flush(true);
                }
                error = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    private void EnsureWriterForToday()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (writer is not null && currentDateUtc == today)
        {
            return;
        }

        writer?.Dispose();
        var path = FilePathForDate(DirectoryPath, today);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        writer = new StreamWriter(stream) { AutoFlush = true };
        currentDateUtc = today;
    }

    public void Dispose()
    {
        lock (sync)
        {
            writer?.Dispose();
            writer = null;
        }
    }
}
