namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Persistenter Fortschritt eines logischen serverseitigen SCM-Ereignisstroms.
/// Die Sequenz ist ausschließlich eine Transport-/Moduswechsel-Marke und wird getrennt
/// vom fachlichen Deduplizierungsschlüssel vergeben.</summary>
public sealed class ScmWorkOrderEventStream
{
    /// <summary>Eindeutiger Schlüssel des logischen Ereignisstroms.</summary>
    public string StreamKey { get; set; } = string.Empty;

    /// <summary>Die zuletzt in diesem Strom vergebene serverseitige Sequenz.</summary>
    public long LastSequence { get; set; }
}
