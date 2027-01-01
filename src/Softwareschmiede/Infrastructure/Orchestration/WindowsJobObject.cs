using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Windows Job Object als harte Prozessgruppierung des gestarteten Agentenbaums.
/// Die Zugehörigkeit wird vom Betriebssystem unabhängig von der Eltern-Kind-Kette verfolgt:
/// Auch Nachkommen, die erst während oder nach dem Kill-Fenster von einem bereits beobachteten
/// Kind erzeugt werden, gehören dem Job an (Windows vererbt die Job-Zugehörigkeit auf Kinder,
/// solange kein Breakaway konfiguriert ist). Damit ist der Endenachweis nicht mehr von der
/// brüchigen PID-Ketten-Erfassung abhängig: <see cref="GetProcessIds"/> liefert die aktuelle,
/// OS-verwaltete Mitgliedermenge und <see cref="Terminate"/> beendet sie als Gruppe.
/// Zusätzlich ist kill-on-close gesetzt: Wird das Handle geschlossen (auch unfreiwillig beim
/// Prozessende der Anwendung), beendet das Betriebssystem alle verbleibenden Mitglieder —
/// eine Agenten-Waise kann die Anwendung damit nicht überleben.</summary>
internal sealed class WindowsJobObject : IDisposable
{
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const int JobObjectBasicProcessIdListClass = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr jobAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr jobHandle, int informationClass, ref JobObjectExtendedLimitInformation information, int informationLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr jobHandle, IntPtr processHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(IntPtr jobHandle, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(IntPtr jobHandle, int informationClass, IntPtr information, int informationLength, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private readonly object _handleSync = new();
    private IntPtr _handle;

    private WindowsJobObject(IntPtr handle)
    {
        _handle = handle;
    }

    /// <summary>Ob das Job-Handle noch gültig ist (nicht geschlossen).</summary>
    internal bool IsValid
    {
        get
        {
            lock (_handleSync)
                return _handle != IntPtr.Zero;
        }
    }

    /// <summary>Erzeugt ein Job Object mit kill-on-close oder <see langword="null"/>, wenn die
    /// Plattform oder der aktuelle Kontext das nicht zulässt. Ein Fehlschlag ist kein
    /// Sicherheitsverlust gegenüber dem bisherigen PID-Nachweis, sondern entbehrt lediglich
    /// der harten Gruppierung; der Aufrufer führt den Nachweis dann in der schwächeren
    /// PID-/Startzeit-Form und weist den Degradationspfad im Nachweistext aus.</summary>
    internal static WindowsJobObject? TryCreate()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        var handle = CreateJobObject(IntPtr.Zero, null);
        if (handle == IntPtr.Zero)
            return null;
        var info = new JobObjectExtendedLimitInformation
        {
            BasicLimitInformation = new JobObjectBasicLimitInformation
            {
                LimitFlags = JobObjectLimitKillOnJobClose,
            },
        };
        if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformationClass, ref info, Marshal.SizeOf<JobObjectExtendedLimitInformation>()))
        {
            CloseHandle(handle);
            return null;
        }
        return new WindowsJobObject(handle);
    }

    /// <summary>Weist den Prozess dem Job zu. Nachkommen des Prozesses gehören dem Job ab der
    /// Zuweisung automatisch an — das schließt genau die Lücke spät erzeugter, von der
    /// PID-Ketten-Erfassung nicht mehr erreichbarer Nachkommen. Schlägt die Zuweisung fehl
    /// (z. B. weil der Prozess bereits beendet ist), bleibt der Job leer und unbrauchbar für
    /// den Nachweis; der Aufrufer wertet das als Degradation.</summary>
    internal bool TryAssign(Process process)
    {
        if (!IsValid)
            return false;
        try
        {
            lock (_handleSync)
            {
                if (_handle == IntPtr.Zero)
                    return false;
                return AssignProcessToJobObject(_handle, process.Handle);
            }
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Beendet sämtliche aktuellen Job-Mitglieder als Gruppe. Im Gegensatz zum
    /// wurzelbasierten Kill erreicht dies auch Waisen und spät erzeugte Nachkommen, weil die
    /// Mitgliedschaft OS-seitig verfolgt wird. Der Aufruf ist idempotent.</summary>
    internal void Terminate()
    {
        if (!IsValid)
            return;
        // Bewusst nicht einmalig: Ein Mitglied kann mitten im Erzeugen eines Nachkommen sein;
        // erst die wiederholte Beendigung in der Nachweisschleife schließt dieses Restfenster,
        // bis die Mitgliedermenge stabil leer ist.
        lock (_handleSync)
        {
            if (_handle != IntPtr.Zero)
                TerminateJobObject(_handle, 1);
        }
    }

    /// <summary>Liefert die aktuell lebenden Mitglieds-PIDs des Jobs — die OS-verwaltete,
    /// elternunabhängige Re-Enumeration nach dem Kill. Gibt es keinen gültigen Handle mehr,
    /// ist die Menge leer; ein Abfragefehler wird als <see langword="null"/> gemeldet, damit
    /// der Nachweis ihn von einem tatsächlich leeren Job unterscheiden kann (fail-closed).</summary>
    internal int[]? GetProcessIds()
    {
        lock (_handleSync)
        {
            if (_handle == IntPtr.Zero)
                return [];
            // Das Ergebnisformat ist: Anzahl der zugewiesenen PIDs, Anzahl der zurückgegebenen
            // PIDs, gefolgt von den PID-Einträgen als UIntPtr-Array. Die Abfrage erfolgt mit
            // großzügigem Puffer; bei überlaufendem Ergebnis wird vergrößert wiederholt.
            for (var capacity = 64; capacity <= 16384; capacity *= 4)
            {
                var size = (2 * IntPtr.Size) + (capacity * IntPtr.Size);
                var buffer = Marshal.AllocHGlobal(size);
                try
                {
                    if (!QueryInformationJobObject(_handle, JobObjectBasicProcessIdListClass, buffer, size, out _))
                        return null;
                    // JOBOBJECT_BASIC_PROCESS_ID_LIST: Die beiden Zähler sind DWORD (je 4 Bytes);
                    // erst das folgende ULONG_PTR-Array ist zeigerbreit. Durch die Ausrichtung des
                    // Arrays beginnt es auf x64 an Offset 8 — die beiden DWORD-Zähler füllen genau
                    // diesen Kopf. Die Zähler dürfen daher niemals zeigerbreit gelesen werden:
                    // Das zweite DWORD läge sonst in den hohen 32 Bits des ersten Werts.
                    var assignedCount = Marshal.ReadInt32(buffer, 0);
                    var returnedCount = Marshal.ReadInt32(buffer, 4);
                    if (returnedCount < assignedCount)
                    {
                        // Eine abgeschnittene Teilliste ist niemals ein Endenachweis. Solange
                        // noch Kapazitätreserve besteht, wird sie wiederholt; danach gilt die
                        // Abfrage fail-closed als unbekannt statt als fälschlich kleine Menge.
                        if (capacity < 16384)
                            continue;
                        return null;
                    }
                    var result = new int[returnedCount];
                    // Das ULONG_PTR-Array folgt den beiden DWORD-Zählern an Offset 8 (auf x64 und
                    // x86 identisch: zwei 4-Byte-Zähler, und 8 ist bereits zeiger-ausgerichtet).
                    const int processIdListOffset = 8;
                    for (var i = 0; i < returnedCount; i++)
                        result[i] = Marshal.ReadIntPtr(buffer, processIdListOffset + (i * IntPtr.Size)).ToInt32();
                    return result;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return null;
        }
    }

    /// <summary>Schließt das Handle. Durch kill-on-close beendet das Betriebssystem dabei alle
    /// verbleibenden Mitglieder hart — der letzte Rückhalt gegen Agenten-Waisen auch dann, wenn
    /// der kooperative Nachweis zuvor gescheitert ist. Der Endenachweis selbst darf sich auf
    /// dieses Ereignis nicht verlassen: Er bleibt die beobachtete leere Mitgliedermenge.</summary>
    public void Dispose()
    {
        IntPtr handle;
        lock (_handleSync)
        {
            handle = _handle;
            _handle = IntPtr.Zero;
            if (handle != IntPtr.Zero)
                CloseHandle(handle);
        }
    }
}
