using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Softwareschmiede.Infrastructure.Orchestration;

internal static class WindowsProcessTree
{
    private const int ProcessBasicInformationClass = 0;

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

    internal static IReadOnlyList<int> GetDescendantProcessIds(int rootProcessId)
    {
        if (!OperatingSystem.IsWindows())
            return [];
        var parents = new Dictionary<int, int>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (TryGetParentProcessId(process, out var parentPid))
                    parents[process.Id] = parentPid;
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

        var result = new List<int>();
        var frontier = new Queue<int>();
        frontier.Enqueue(rootProcessId);
        while (frontier.Count > 0)
        {
            var parent = frontier.Dequeue();
            foreach (var pair in parents.Where(pair => pair.Value == parent))
            {
                if (result.Contains(pair.Key) || pair.Key == rootProcessId)
                    continue;
                result.Add(pair.Key);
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
        // StartTime ist lokal und auf Systemauflösung gerundet; die Vergleichstoleranz deckt
        // die Rundungs- und Zeitzonenkonvertierungsunschärfe ab, liegt aber weit unter jeder
        // realistischen PID-Reuse-Zeitskala.
        return Math.Abs((actual.Value.ToUniversalTime() - expectedStartTimeUtc.Value).TotalSeconds) < 2.0;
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
