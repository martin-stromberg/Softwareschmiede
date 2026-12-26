using System.Runtime.InteropServices;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Befund einer Prüfung der Benutzerumgebung auf Verschmutzung durch session-interne
/// Orchestrierungspfade (Issue #604).</summary>
/// <param name="PersistedUserEntries">Session-interne Einträge des persistenten Benutzer-PATH
/// (HKCU\Environment\Path); leer, wenn keine Verschmutzung persistiert ist.</param>
/// <param name="ProcessEntries">Session-interne Einträge des aktuellen Prozess-PATH; leer, wenn der
/// laufende Prozess keine solchen Einträge geerbt hat.</param>
public sealed record OrchestrationPathPollutionReport(
    IReadOnlyList<string> PersistedUserEntries,
    IReadOnlyList<string> ProcessEntries)
{
    /// <summary><see langword="true"/>, wenn mindestens ein session-interner Eintrag gefunden wurde.</summary>
    public bool IsPolluted => PersistedUserEntries.Count > 0 || ProcessEntries.Count > 0;
}

/// <summary>Erkennung der PATH-Verschmutzung durch den Isolationsbruch der Orchestrierungs-Sessions
/// (Issue #604): Der Devin-Updater schreibt innerhalb einer isolierten Session den flüchtigen
/// session-internen bin-Pfad in die reale persistente Benutzerumgebung (HKCU\Environment), weil die
/// Isolation die Registry nicht virtualisiert. Das Produkt erkennt diesen Zustand zuverlässig und
/// meldet ihn durable mit Abhilfeanleitung — es verändert die Benutzer-Registry dabei selbst niemals,
/// weil der Benutzer-PATH nicht ausschließlich der Anwendung gehört.</summary>
public static class OrchestrationUserEnvironmentInspector
{
    /// <summary>Das produktseitig kontrollierte, stabile Pfadsegment der Orchestrierungs-Sessionroots.</summary>
    public const string SessionRootSegment = "orchestration-sessions";

    /// <summary>Liefert alle Einträge eines PATH-Werts, die in ein Orchestrierungs-Sessionroot zeigen.
    /// Der Vergleich erfolgt segmentweise ( OrdinalIgnoreCase ) statt als Substring, damit
    /// unbeteiligte Verzeichnisse wie <c>orchestration-sessions-backup</c> niemals fälschlich
    /// als session-intern gelten.</summary>
    public static IReadOnlyList<string> FindSessionInternalEntries(string? pathValue)
    {
        if (string.IsNullOrWhiteSpace(pathValue))
            return Array.Empty<string>();
        var result = new List<string>();
        foreach (var entry in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IsSessionInternalPath(entry))
                result.Add(entry);
        }
        return result;
    }

    /// <summary><see langword="true"/>, wenn der Pfad das Verzeichnissegment
    /// <c>orchestration-sessions</c> enthält — also zwangsläufig in die flüchtige, produktseitig
    /// kontrollierte Session-Isolation zeigt. UNC-/Laufwerkspräfixe und Trennzeichenvarianten
    /// werden normalisiert; der Vergleich ist segmentweise OrdinalIgnoreCase.</summary>
    public static bool IsSessionInternalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        string normalized;
        try
        {
            normalized = Path.GetFullPath(path.Trim());
        }
        catch (Exception)
        {
            // Nicht normalisierbare Einträge gelten nicht als session-intern: Eine Erkennung
            // auf unsicherer Grundlage würde die Abhilfeanleitung womöglich auf unbeteiligte
            // Benutzerpfade lenken — die Verschmutzungserkennung bleibt beweisbar präzise.
            return false;
        }
        foreach (var segment in normalized.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (string.Equals(segment, SessionRootSegment, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Liest den persistenten Benutzer-PATH (unter Windows HKCU\Environment\Path) und
    /// liefert die session-internen Einträge. Auf Nicht-Windows-Systemen oder bei Lesefehlern
    /// wird eine leere Liste geliefert — die Erkennung ist best effort und niemals werfend.</summary>
    public static IReadOnlyList<string> InspectPersistedUserPath()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return Array.Empty<string>();
        try
        {
            var value = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);
            return FindSessionInternalEntries(value);
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Kombinierter Befund: persistierte Benutzer-PATH-Einträge und die bereits in den
    /// laufenden Prozess geerbten Einträge. Der Prozessbefund ist relevant, weil ein Prozess-
    /// snapshot die Verschmutzung auch dann weiterträgt, wenn die Registry bereits bereinigt wurde —
    /// erst ein vollständiger Anwendungsneustart behebt die geerbte Verschmutzung.</summary>
    public static OrchestrationPathPollutionReport Inspect()
    {
        var persisted = InspectPersistedUserPath();
        IReadOnlyList<string> processEntries;
        try
        {
            processEntries = FindSessionInternalEntries(Environment.GetEnvironmentVariable("PATH"));
        }
        catch (Exception)
        {
            processEntries = Array.Empty<string>();
        }
        return new OrchestrationPathPollutionReport(persisted, processEntries);
    }
}
