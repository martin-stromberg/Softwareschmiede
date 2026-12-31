namespace Softwareschmiede.Orchestrator.Sessions;

/// <summary>Kompakte Tagebuch-Schreibhilfe für die Session-Schicht: einzeilige Meldungen
/// als strukturierte Einträge. Folgt dem Muster der Pull-Schicht (WriteDiary).</summary>
internal static class DiaryAppendExtensions
{
    internal static void Append(this OperationsDiary diary, string level, string component, string meldung)
    {
        diary.TryWrite(level, component, "meldung", new { meldung }, out _);
    }
}
