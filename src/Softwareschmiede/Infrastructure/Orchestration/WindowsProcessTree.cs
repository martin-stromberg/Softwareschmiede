using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal static class WindowsProcessTree
{
    private const int ProcessBasicInformationClass = 0;

    // Identitätstoleranz der Inkarnationserkennung konsistent zu ProcessExists: StartTime ist
    // systemauflösungsgerundet; die Toleranz deckt diese Unschärfe ab, liegt aber weit unter
    // jeder realistischen PID-Reuse-Zeitskala.
    private const double ProcessIdentityToleranceSeconds = 2.0;

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2First;
        public IntPtr Reserved2Second;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        ref ProcessBasicInformation processInformation,
        int processInformationLength,
        ref int returnLength);

    internal static IReadOnlyList<int> GetDescendantProcessIds(int rootProcessId, DateTime? rootProcessStartTimeUtc = null)
    {
        if (!OperatingSystem.IsWindows())
            return [];
        return SelectDescendantProcessIds(CaptureProcessSnapshot(), rootProcessId, rootProcessStartTimeUtc);
    }

    /// <summary>Identitätsbewusste Variante von <see cref="GetDescendantProcessIds"/>:
    /// Liefert zu jedem Descendant die Startzeit aus demselben Snapshot, ohne sie erneut
    /// racy abzufragen. Descendants mit unlesbarer Startzeit bleiben als Identität mit
    /// <see langword="null"/>-Startzeit enthalten, damit sie fail-closed weitergeprüft
    /// werden können statt still aus dem Nachweis zu verschwinden.</summary>
    internal static IReadOnlyList<(int ProcessId, DateTime? StartTimeUtc)> GetDescendantProcessIdentities(int rootProcessId, DateTime? rootProcessStartTimeUtc = null)
    {
        if (!OperatingSystem.IsWindows())
            return [];
        return SelectDescendantProcessIdentities(CaptureProcessSnapshot(), rootProcessId, rootProcessStartTimeUtc);
    }

    private static IReadOnlyList<(int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)> CaptureProcessSnapshot()
    {
        var snapshot = new List<(int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (TryGetParentProcessId(process, out var parentPid))
                {
                    DateTime? startTimeUtc = null;
                    try
                    {
                        startTimeUtc = process.StartTime.ToUniversalTime();
                    }
                    catch (Exception)
                    {
                        // Unlesbare Startzeit: Der Eintrag bleibt identitätslos im Snapshot
                        // und wird von der Auswahl fail-closed als Kandidat behandelt.
                    }
                    snapshot.Add((process.Id, parentPid, startTimeUtc));
                }
            }
            catch (InvalidOperationException)
            {
                // Prozess ist zwischen Aufzählung und Abfrage bereits beendet.
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Geschützte Systemprozesse sind für den gestarteten CLI-Baum irrelevant.
            }
            finally
            {
                process.Dispose();
            }
        }
        return snapshot;
    }

    /// <summary>Rein logische Descendant-Auswahl über einem Prozess-Snapshot. Der
    /// Kausalitätsfilter prüft jede Parent-Kante der BFS-Expansion: Ein echter Nachkomme
    /// kann nicht vor dem Prozess erzeugt worden sein, dessen Kind er gerade sein soll —
    /// weder vor der Wurzel noch vor einem Zwischenprozess. Ein Kandidat, dessen lesbare
    /// Startzeit vor der lesbaren Startzeit seines scheinbaren Elterneintrags (oder vor dem
    /// Root-Start) liegt, ist daher nachweislich ein Fremdprozess aus einer früheren
    /// Inkarnation der wiederverwendeten Parent-PID. Sein Teilbaum wird nicht traversiert,
    /// weil die Parent-Kette über den Fremdprozess läuft. Kandidaten ohne lesbare Startzeit
    /// bleiben fail-closed enthalten. Ohne übergebenen Root-Startzeitpunkt wird er konsistent
    /// aus demselben Snapshot abgeleitet, sofern die Wurzel darin enthalten ist.</summary>
    internal static IReadOnlyList<int> SelectDescendantProcessIds(
        IReadOnlyList<(int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)> snapshot,
        int rootProcessId,
        DateTime? rootProcessStartTimeUtc)
        => SelectDescendantProcessIdentities(snapshot, rootProcessId, rootProcessStartTimeUtc)
            .Select(identity => identity.ProcessId)
            .ToArray();

    /// <summary>Identitätsbewusste Variante der Descendant-Auswahl: dieselbe Auswahllogik
    /// wie <see cref="SelectDescendantProcessIds"/>, aber projiziert die Startzeit aus
    /// demselben Snapshot in das Ergebnis (<see langword="null"/> bei unlesbarer
    /// Startzeit). Zusätzlich wirkt die Root-Inkarnationsprüfung: Weicht die lesbare
    /// Startzeit eines Snapshot-Root-Eintrags um mindestens die Identitätstoleranz von
    /// einer übergebenen erwarteten Root-Startzeit ab, ist der sichtbare Root-Prozess
    /// nachweislich eine andere, per PID-Reuse entstandene Inkarnation — Kinder dieser
    /// fremden Inkarnation wären zeitlich plausibel und würden adoptiert, also wird die
    /// Expansion von dieser PID verworfen (leere Menge). Fehlt der Root-Eintrag im
    /// Snapshot, ist die Wurzel beendet ohne Wiederverwendung — der Normalfall nach dem
    /// Kill — und die Enumeration läuft regulär weiter, weil verwaiste echte Nachkommen
    /// weiterhin auffindbar sein müssen. Ist die Startzeit des Root-Eintrags dagegen
    /// unlesbar, ist die Inkarnation nicht verifizierbar; die Enumeration läuft dann
    /// ebenfalls weiter, weil das Verwerfen echte Überlebende unsichtbar machen würde —
    /// der inklusive Pfad erzeugt keine falsche Sicherheit, sondern höchstens zusätzlich
    /// geprüfte Kandidaten.</summary>
    internal static IReadOnlyList<(int ProcessId, DateTime? StartTimeUtc)> SelectDescendantProcessIdentities(
        IReadOnlyList<(int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)> snapshot,
        int rootProcessId,
        DateTime? rootProcessStartTimeUtc)
    {
        var rootEntry = snapshot
            .Where(entry => entry.ProcessId == rootProcessId)
            .Select(entry => ((int ProcessId, int ParentProcessId, DateTime? StartTimeUtc)?)entry)
            .FirstOrDefault();
        if (rootProcessStartTimeUtc is null)
        {
            rootProcessStartTimeUtc = rootEntry?.StartTimeUtc;
        }
        else if (rootEntry is { StartTimeUtc: not null } entry
            && Math.Abs((entry.StartTimeUtc!.Value - rootProcessStartTimeUtc.Value).TotalSeconds) >= ProcessIdentityToleranceSeconds)
        {
            return [];
        }
        var parents = new Dictionary<int, int>();
        var startTimes = new Dictionary<int, DateTime?>();
        foreach (var snapshotEntry in snapshot)
        {
            parents[snapshotEntry.ProcessId] = snapshotEntry.ParentProcessId;
            startTimes[snapshotEntry.ProcessId] = snapshotEntry.StartTimeUtc;
        }

        var result = new List<(int ProcessId, DateTime? StartTimeUtc)>();
        var frontier = new Queue<int>();
        frontier.Enqueue(rootProcessId);
        while (frontier.Count > 0)
        {
            var parent = frontier.Dequeue();
            foreach (var pair in parents.Where(pair => pair.Value == parent))
            {
                if (result.Any(existing => existing.ProcessId == pair.Key) || pair.Key == rootProcessId)
                    continue;
                if (startTimes.TryGetValue(pair.Key, out var startTimeUtc) && startTimeUtc is not null)
                {
                    // Die Kausalitätsvergleiche sind bewusst strikt und ohne die
                    // Identitätstoleranz: Ein echtes Kind kann niemals vor seinem
                    // Elternprozess erzeugt werden; die Toleranz dient ausschließlich
                    // der Inkarnationserkennung derselben PID, nicht der Kante.
                    // Tiefe Unmöglichkeitsbedingung gegen den Root-Start.
                    if (rootProcessStartTimeUtc is not null && startTimeUtc.Value < rootProcessStartTimeUtc.Value)
                        continue;
                    // Kanten-Kausalität gegen den aktuellen Expansionsparent: Auch ein nach
                    // der Wurzel gestarteter Fremdprozess ist erkennbar, wenn er älter ist
                    // als die Prozess-Inkarnation, deren Kind er zu sein vorgibt.
                    if (startTimes.TryGetValue(parent, out var parentStartTimeUtc)
                        && parentStartTimeUtc is not null
                        && startTimeUtc.Value < parentStartTimeUtc.Value)
                        continue;
                }
                result.Add((pair.Key, startTimeUtc));
                frontier.Enqueue(pair.Key);
            }
        }
        return result;
    }

    internal static bool ProcessExists(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Liest die Startzeit eines Prozesses als Identitätsmerkmal gegen PID-Reuse.
    /// <see langword="null"/>, wenn der Prozess nicht existiert oder die Startzeit nicht
    /// lesbar ist.</summary>
    internal static DateTime? TryGetProcessStartTime(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.HasExited ? null : process.StartTime;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Identitätsbewusste Existenzprüfung: Existiert zur PID ein Prozess mit einer
    /// abweichenden Startzeit, handelt es sich nachweislich um einen anderen Prozess
    /// (PID-Reuse) — der ursprünglich gemeinte Prozess existiert dann nicht mehr und die
    /// Prüfung liefert <see langword="false"/>. Ist die Startzeit des laufenden Prozesses
    /// dagegen nicht lesbar, kann die Identität nicht ausgeschlossen werden; fail-closed
    /// gilt der Prozess als weiterhin existent, damit ein fremder Prozess niemals als
    /// Nachweis des Endes herhalten kann.</summary>
    internal static bool ProcessExists(int processId, DateTime? expectedStartTimeUtc)
    {
        if (!ProcessExists(processId))
            return false;
        if (expectedStartTimeUtc is null)
            return true;
        var actual = TryGetProcessStartTime(processId);
        if (actual is null)
        {
            // Identität nicht verifizierbar: fail-closed als existent werten.
            return true;
        }
        return Math.Abs((actual.Value.ToUniversalTime() - expectedStartTimeUtc.Value).TotalSeconds) < ProcessIdentityToleranceSeconds;
    }

    private static bool TryGetParentProcessId(Process process, out int parentProcessId)
    {
        parentProcessId = 0;
        var info = new ProcessBasicInformation();
        var returnLength = 0;
        var size = Marshal.SizeOf<ProcessBasicInformation>();
        var status = NtQueryInformationProcess(process.Handle, ProcessBasicInformationClass, ref info, size, ref returnLength);
        if (status != 0)
            return false;
        parentProcessId = info.InheritedFromUniqueProcessId.ToInt32();
        return parentProcessId > 0;
    }
}
